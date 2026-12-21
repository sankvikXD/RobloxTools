using System.Runtime.InteropServices;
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
    readonly List<CropBuffer> buffers = [new()];
    bool useStaging;
    internal bool UsingStaging => buffers[0].UsingStaging && useStaging;
    internal int BufferBytes => buffers.Sum(b => b.BufferBytes);
    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMemoryBufferByteAccess { void GetBuffer(out nint address, out uint size); }
    public readonly int Width, Height;
    internal volatile bool Resized;

    public GameCapture(GameWindow game, bool watching = false)
    {
        useStaging = watching;
        if (!game.Exists || !GraphicsCaptureSession.IsSupported()) throw new InvalidOperationException();
        var factory = GraphicsCaptureItem.As<ICaptureInterop>();
        var ptr = factory.CreateForWindow(game.Handle, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
        GraphicsCaptureItem item;
        try { item = GraphicsCaptureItem.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
        Width = item.Size.Width;
        Height = item.Size.Height;
        device = CreateDevice();
        try
        {
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            if (watching) LimitFrameRate(session);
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

    // WinRT IGraphicsCaptureSession5 extends IInspectable. Keep the 19041 SDK
    // target and query this optional interface only on systems that expose it.
    [ComImport, Guid("67C0EA62-1F85-5061-925A-239BE0AC09CB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICaptureInterval
    {
        void GetIids(out uint count, out nint ids);
        void GetRuntimeClassName(out nint name);
        void GetTrustLevel(out int level);
        long GetMinUpdateInterval();
        void SetMinUpdateInterval(long ticks);
    }

    static void LimitFrameRate(GraphicsCaptureSession session)
    {
        if (!Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent(
            "Windows.Graphics.Capture.GraphicsCaptureSession","MinUpdateInterval")) return;
        try { session.As<ICaptureInterval>().SetMinUpdateInterval(TimeSpan.FromMilliseconds(125).Ticks); }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException) { }
    }

    public async Task<BitmapSource> Read(Int32Rect area, CancellationToken token, bool compare = false)
    {
        if (area.IsEmpty) area = new Int32Rect(0,0,Width,Height);
        if (buffers[0].previous is { } previous && buffers[0].Has(new(0,0,Width,Height)) && !buffers[0].Has(area) &&
            !frames.Reader.TryPeek(out _) && !Resized && !frames.Reader.Completion.IsCompleted)
        {
            token.ThrowIfCancellationRequested();
            var crop = new CroppedBitmap(previous,area);
            crop.Freeze();
            return crop;
        }
        await Update([area],token,compare);
        return Snapshot()!;
    }

    // Copy all selected rectangles from one frame before releasing it. Each region
    // has its own comparison buffer so movement elsewhere does not trigger OCR.
    internal async Task<ScanResult[]> Scan(Int32Rect[] areas, OcrEngine engine,
        CancellationToken token, bool compare, int show,int numbers,int confirm)
    {
        await Update(areas,token,compare);
        var results = new ScanResult[areas.Length];
        for (int i=0;i<areas.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            results[i] = await buffers[i].Recognize(engine,i==show,(numbers & (1<<i))!=0,(confirm & (1<<i))!=0,token);
        }
        return results;
    }

    internal record struct ScanResult(string? Text,BitmapSource? Preview);

    async Task Update(Int32Rect[] areas,CancellationToken token,bool compare)
    {
        token.ThrowIfCancellationRequested();
        if (Resized) throw new SizeChangedException();
        foreach (var area in areas)
            if (area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0 ||
                area.X > Width-area.Width || area.Y > Height-area.Height) throw new ArgumentOutOfRangeException(nameof(areas));
        while (buffers.Count<areas.Length) buffers.Add(new());
        if (!frames.Reader.TryRead(out var frame))
        {
            if (!frames.Reader.Completion.IsCompleted && areas.Select((a,i)=>buffers[i].Has(a)).All(x=>x)) return;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(3500);
            frame = await frames.Reader.ReadAsync(limit.Token);
        }
        using (frame)
        {
            if (frame.ContentSize.Width != Width || frame.ContentSize.Height != Height) throw new SizeChangedException();
            using var surface = frame.Surface;
            SoftwareBitmap? fallback=null;
            try
            {
                for (int i=0;i<areas.Length;i++)
                {
                    var buffer=buffers[i];
                    bool check=buffer.Prepare(areas[i]) && compare;
                    int copied=useStaging ? buffer.Copy(surface,check) : -1;
                    if (copied<0)
                    {
                        useStaging=false;
                        fallback ??= await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface);
                        token.ThrowIfCancellationRequested();
                        buffer.Copy(fallback,check);
                    }
                }
            }
            finally { fallback?.Dispose(); }
        }
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDxgiAccess { nint GetInterface(in Guid iid); }

    [DllImport("RobloxCore.dll")]
    static extern int CopyCaptureRegion(nint texture,ref nint staging,int x,int y,int width,int height,
        nint output,int pitch,int capacity,bool compare);

    // The returned address is valid only for the lifetime of the locked reference.
    internal static nint Pixels(Windows.Foundation.IMemoryBufferReference reference,
        BitmapPlaneDescription plane,int width,int height)
    {
        reference.As<IMemoryBufferByteAccess>().GetBuffer(out var address,out var size);
        if (address == 0 || plane.StartIndex < 0 || plane.Stride < width*4L ||
            plane.StartIndex+(height-1L)*plane.Stride+width*4L > size) throw new SizeChangedException();
        return address + plane.StartIndex;
    }

    static unsafe bool CopyRegion(SoftwareBitmap source, Int32Rect area, SoftwareBitmap target,bool compare)
    {
        using var input = source.LockBuffer(BitmapBufferAccessMode.Read);
        using var output = target.LockBuffer(BitmapBufferAccessMode.ReadWrite);
        using var src = input.CreateReference();
        using var dst = output.CreateReference();
        var a = input.GetPlaneDescription(0);
        var b = output.GetPlaneDescription(0);
        var start = (byte*)Pixels(src,a,area.X+area.Width,area.Y+area.Height) + (long)area.Y*a.Stride + area.X*4;
        var dest = (byte*)Pixels(dst,b,area.Width,area.Height);
        int stride = checked(area.Width*4);
        for (int y=0;y<area.Height;y++)
        {
            var line = new ReadOnlySpan<byte>(start+(long)y*a.Stride,stride);
            var row = new Span<byte>(dest+(long)y*b.Stride,stride);
            if (compare && line.SequenceEqual(row)) continue;
            compare = false;
            line.CopyTo(row);
        }
        return !compare;
    }

    internal BitmapSource? Snapshot(int index=0) => buffers[index].Snapshot();

    sealed class CropBuffer : IDisposable
    {
        internal BitmapSource? previous;
        Int32Rect area;
        SoftwareBitmap? region;
        nint staging;
        bool changed;
        internal bool UsingStaging => staging!=0;
        internal int BufferBytes => region == null ? 0 : checked(region.PixelWidth*region.PixelHeight*4);
        internal bool Has(Int32Rect rect) => region!=null && area==rect;

        internal bool Prepare(Int32Rect rect)
        {
            if (Has(rect)) return true;
            Dispose();
            area=rect;
            region=new SoftwareBitmap(BitmapPixelFormat.Bgra8,area.Width,area.Height,BitmapAlphaMode.Ignore);
            return false;
        }

        internal int Copy(IDirect3DSurface surface,bool compare)
        {
            int result=TryCopy(surface,area,region!,compare);
            if (result<0) ReleaseStaging();
            if (result>0) Changed();
            return result;
        }

        internal void Copy(SoftwareBitmap source,bool compare)
        {
            if (CopyRegion(source,area,region!,compare)) Changed();
        }

        void Changed() { previous=null; changed=true; }

        internal async Task<ScanResult> Recognize(OcrEngine engine,bool show,bool numeric,bool confirm,CancellationToken token)
        {
            string? text=null;
            if (numeric && (changed || confirm))
            {
                text=await Recognition.ReadNumber(Snapshot()!,engine,confirm,token);
                changed=false;
            }
            else if (changed)
            {
                int side=Math.Max(area.Width,area.Height);
                text=side>=1200 && side<=OcrEngine.MaxImageDimension
                    ? await Recognition.Read(region!,engine)
                    : await Recognition.Read(Snapshot()!,engine);
                changed=false;
            }
            if (!show) previous=null;
            return new(text,show ? Snapshot() : null);
        }

        int TryCopy(IDirect3DSurface surface,Int32Rect area,SoftwareBitmap target,bool compare)
        {
            nint texture = 0;
            try
            {
                texture = surface.As<IDxgiAccess>().GetInterface(new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C"));
                using var output = target.LockBuffer(BitmapBufferAccessMode.ReadWrite);
                using var reference = output.CreateReference();
                var plane = output.GetPlaneDescription(0);
                var ptr = Pixels(reference,plane,area.Width,area.Height);
                return CopyCaptureRegion(texture,ref staging,area.X,area.Y,area.Width,area.Height,ptr,plane.Stride,
                    checked((area.Height-1)*plane.Stride+area.Width*4),compare);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException)
            {
                return -1;
            }
            finally { if (texture != 0) Marshal.Release(texture); }
        }

        void ReleaseStaging()
        {
            if (staging != 0) Marshal.Release(staging);
            staging = 0;
        }

        internal BitmapSource? Snapshot()
        {
            if (previous != null || region == null) return previous;
            using var locked = region.LockBuffer(BitmapBufferAccessMode.Read);
            using var reference = locked.CreateReference();
            var plane = locked.GetPlaneDescription(0);
            var pixels = Pixels(reference,plane,region.PixelWidth,region.PixelHeight);
            previous = BitmapSource.Create(region.PixelWidth,region.PixelHeight,96,96,PixelFormats.Bgr32,null,
                pixels,checked((region.PixelHeight-1)*plane.Stride+region.PixelWidth*4),plane.Stride);
            previous.Freeze();
            return previous;
        }

        public void Dispose()
        {
            region?.Dispose();
            region=null;
            previous=null;
            ReleaseStaging();
        }
    }

    public void Dispose()
    {
        if (pool != null) pool.FrameArrived -= Arrived;
        frames.Writer.TryComplete();
        while (frames.Reader.TryRead(out var pending)) pending.Dispose();
        foreach (var buffer in buffers) buffer.Dispose();
        session?.Dispose();
        pool?.Dispose();
        device?.Dispose();
    }
}

internal sealed class SizeChangedException : Exception;

internal static class Recognition
{
    internal static async Task<string> ReadNumber(BitmapSource source,OcrEngine engine,
        bool confirm=false,CancellationToken token=default)
    {
        // Keep the normal fast path. For a suspicious jump, use different pixels
        // on the next poll even if Eco skipped copying an unchanged frame.
        if (!confirm)
        {
            var raw=await Read(source,engine);
            if (NumberTracker.Parse(raw)!=null) return raw;
            token.ThrowIfCancellationRequested();
            return Contrast(source) is {} enhanced ? await ReadEnhanced(enhanced,engine) : raw;
        }
        if (Contrast(source) is {} retry)
        {
            var second=await ReadEnhanced(retry,engine);
            if (NumberTracker.Parse(second)!=null) return second;
            token.ThrowIfCancellationRequested();
        }
        return await Read(source,engine);
    }

    // Aim for a single OCR line at consistent scale across window sizes.
    static Task<string> ReadEnhanced(BitmapSource source,OcrEngine engine)
    {
        double scale=Math.Min(4,Math.Min(64d/source.PixelHeight,1400d/source.PixelWidth));
        return Read(source,engine,scale);
    }

    // Isolate bright HUD digits from their dark outline (or dark text on light
    // backgrounds). The original preview and alert image are never changed.
    internal static BitmapSource? Contrast(BitmapSource source)
    {
        int w=source.PixelWidth,h=source.PixelHeight;
        if ((long)w*h>2_000_000 || source.Format.BitsPerPixel!=32) return null;
        var pixels=new byte[w*h*4];
        source.CopyPixels(pixels,w*4,0);
        Span<int> histogram=stackalloc int[256];
        histogram.Clear();
        for (int i=0;i<pixels.Length;i+=4)
        {
            byte gray=(byte)((29*pixels[i]+150*pixels[i+1]+77*pixels[i+2])>>8);
            histogram[gray]++;
            pixels[i]=gray;
        }
        int low=0,high=255,mid=0;
        int tail=w*h/100,remaining=tail;
        while (remaining>=histogram[low]) remaining-=histogram[low++];
        remaining=tail;
        while (remaining>=histogram[high]) remaining-=histogram[high--];
        remaining=w*h/2;
        while (remaining>=histogram[mid]) remaining-=histogram[mid++];
        if (high-low<10) return null;
        bool bright=high-mid>=mid-low;
        int threshold=((bright ? high : low)+mid)/2;
        int pad=Math.Clamp(h/6,4,24),width=w+2*pad,height=h+2*pad;
        var output=new byte[width*height*4];
        Array.Fill(output,(byte)255);
        for (int y=0;y<h;y++)
        for (int x=0;x<w;x++)
        {
            int gray=pixels[(y*w+x)*4];
            if (bright ? gray<=threshold : gray>=threshold) continue;
            int dest=((y+pad)*width+x+pad)*4;
            output[dest]=output[dest+1]=output[dest+2]=0;
        }
        var result=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr32,null,output,width*4);
        result.Freeze();
        return result;
    }

    public static async Task<string> Read(BitmapSource source, OcrEngine engine,double? scaleOverride=null)
    {
        var maxSide = Math.Max(source.PixelWidth, source.PixelHeight);
        double scale = Math.Min(scaleOverride ?? (maxSide < 1200 ? 2 : 1), (double)OcrEngine.MaxImageDimension / maxSide);
        if (scale != 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        int w = source.PixelWidth, h = source.PixelHeight;
        using var image = new SoftwareBitmap(BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Ignore);
        using (var locked = image.LockBuffer(BitmapBufferAccessMode.Write))
        using (var reference = locked.CreateReference())
        {
            var plane = locked.GetPlaneDescription(0);
            var pixels = GameCapture.Pixels(reference,plane,w,h);
            source.CopyPixels(Int32Rect.Empty,pixels,checked((h-1)*plane.Stride+w*4),plane.Stride);
        }
        return await Read(image,engine);
    }

    public static async Task<string> Read(SoftwareBitmap image, OcrEngine engine)
    {
        var result = await engine.RecognizeAsync(image);
        return string.Join("\n", result.Lines.Select(line => line.Text));
    }
}

