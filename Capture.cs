using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using WinRT;

namespace RobloxTools;

internal record GameWindow(nint Handle, int Pid)
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint hwnd, int cmd);

    [StructLayout(LayoutKind.Sequential)]
    struct PlayerInfo { public nint Window; public int Pid; }
    [DllImport("RobloxCore.dll")] static extern int ListPlayerWindows([Out] PlayerInfo[] items, int capacity);
    [DllImport("RobloxCore.dll")] public static extern bool ArrangeProfiles(nint parent, nint[] windows, int count);

    public static GameWindow[] List()
    {
        var buffer = new PlayerInfo[16];
        int count;
        while ((count = ListPlayerWindows(buffer, buffer.Length)) > buffer.Length)
            buffer = new PlayerInfo[count + 4];
        return buffer.Take(count).Select(x => new GameWindow(x.Window,x.Pid)).ToArray();
    }
    public bool Exists => IsWindowVisible(Handle) && GetWindowThreadProcessId(Handle, out var id) != 0 && id == Pid;
    public bool Minimized => IsIconic(Handle);
    public void Focus()
    {
        if (!Exists) return;
        if (IsIconic(Handle)) ShowWindowAsync(Handle, 9);
        SetForegroundWindow(Handle);
    }
}

// Windows Graphics Capture targets one game window, so other apps and the HUD never enter the OCR image.
internal sealed class GameCapture : IDisposable
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICaptureInterop
    {
        nint CreateForWindow(nint window, in Guid iid);
    }

    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels,
        uint count, uint sdkVersion, out nint device, out int level, out nint context);
    [DllImport("d3d11.dll")]
    static extern int CreateDirect3D11DeviceFromDXGIDevice(nint device, out nint result);

    static IDirect3DDevice CreateDevice()
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, 32, 0, 0, 7, out var device, out _, out var context));
        nint dxgi = 0, result = 0;
        try
        {
            var id = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, ref id, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out result));
            return MarshalInterface<IDirect3DDevice>.FromAbi(result);
        }
        finally
        {
            if (result != 0) Marshal.Release(result);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(context);
            Marshal.Release(device);
        }
    }

    readonly IDirect3DDevice device;
    readonly Direct3D11CaptureFramePool pool;
    readonly GraphicsCaptureSession session;
    // WGC emits frames only when a window changes. Keep the latest update
    // between OCR polls, and reuse the previous crop for a stationary window.
    readonly Channel<Direct3D11CaptureFrame> frames = Channel.CreateBounded<Direct3D11CaptureFrame>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest }, f => f.Dispose());
    BitmapSource? previous;
    Int32Rect previousArea;
    readonly byte[] buffer;
    public readonly int Width, Height;
    internal volatile bool Resized;

    public GameCapture(GameWindow game)
    {
        if (!game.Exists || !GraphicsCaptureSession.IsSupported()) throw new InvalidOperationException();
        var factory = GraphicsCaptureItem.As<ICaptureInterop>();
        var ptr = factory.CreateForWindow(game.Handle, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
        GraphicsCaptureItem item;
        try { item = GraphicsCaptureItem.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
        Width = item.Size.Width;
        Height = item.Size.Height;
        buffer = new byte[checked(Width * Height * 4)];
        device = CreateDevice();
        try
        {
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            pool.FrameArrived += Arrived;
            session.StartCapture();
        }
        catch { Dispose(); throw; }
    }

    void Arrived(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            var frame = sender.TryGetNextFrame();
            if (frame == null) return;
            if (frame.ContentSize.Width != Width || frame.ContentSize.Height != Height) Resized = true;
            if (!frames.Writer.TryWrite(frame)) frame.Dispose();
        }
        catch (Exception e) { frames.Writer.TryComplete(e); }
    }

    public async Task<BitmapSource> Read(Int32Rect area, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Resized) throw new SizeChangedException();
        if (area.IsEmpty) area = new Int32Rect(0,0,Width,Height);
        if (!frames.Reader.TryRead(out var frame))
        {
            if (previous != null && !frames.Reader.Completion.IsCompleted)
            {
                if (previousArea == area) return previous;
                if (previousArea.Width == Width && previousArea.Height == Height) return new CroppedBitmap(previous,area);
            }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(3500);
            frame = await frames.Reader.ReadAsync(limit.Token);
        }
        using (frame)
        {
            if (frame.ContentSize.Width != Width || frame.ContentSize.Height != Height) throw new SizeChangedException();
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
            token.ThrowIfCancellationRequested();
            bitmap.CopyToBuffer(buffer.AsBuffer());
            int stride = area.Width * 4;
            if (area.Width != Width || area.Y != 0)
                for (int i = 0; i < area.Height; ++i)
                    Buffer.BlockCopy(buffer, ((area.Y + i) * Width + area.X) * 4, buffer, i * stride, stride);
            previous = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, buffer, stride);
            previous.Freeze();
            previousArea = area;
            return previous;
        }
    }
    public void Dispose()
    {
        if (pool != null) pool.FrameArrived -= Arrived;
        frames.Writer.TryComplete();
        while (frames.Reader.TryRead(out var pending)) pending.Dispose();
        session?.Dispose();
        pool?.Dispose();
        device?.Dispose();
    }
}

internal sealed class SizeChangedException : Exception;

internal static class Recognition
{
    public static async Task<string> Read(BitmapSource source, OcrEngine engine)
    {
        var maxSide = Math.Max(source.PixelWidth, source.PixelHeight);
        double scale = Math.Min(maxSide < 1200 ? 2 : 1, (double)OcrEngine.MaxImageDimension / maxSide);
        if (scale != 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        int w = source.PixelWidth, h = source.PixelHeight;
        byte[] pixels = new byte[w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        using var image = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(image);
        return string.Join("\n", result.Lines.Select(line => line.Text));
    }
}

