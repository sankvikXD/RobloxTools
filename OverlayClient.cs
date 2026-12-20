using System.ComponentModel;
using System.IO.Compression;
using System.Windows.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;

namespace RobloxTools;

// Bound to one HWND + PID for its entire lifetime. Only the webhook transport is shared.
internal sealed class OverlayClient(int number, GameWindow window) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public GameWindow Window { get; } = window;
    public string Name { get; } = $"Client {number}";
    public string Pid => $"PID {Window.Pid}";
    public int LanguageIndex { get; set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public Int32Rect Area { get; private set; }
    public bool Attached => !Area.IsEmpty;
    public bool Running => run != null;
    public bool Paused { get; private set; }
    public string State => Error.Length > 0 ? "Needs attention" :
        Running ? Paused ? "Paused" : "Watching" : Attached ? "Attached" : "Detached";
    public string Color => Error.Length > 0 ? "#FFB294" :
        Running ? Paused ? "#E9BF84" : "#86DDB1" : Attached ? "#84BCEE" : "#878B95";
    public string ActionLabel => Attached ? "Detach" : "Attach";
    public string Text { get; private set; } = "";
    public string Counter => $"Sent: {sent}";
    public string Error { get; private set; } = "";
    public BitmapSource? Preview { get; private set; }
    internal bool Eco;
    internal long Skipped { get; private set; }
#if DEBUG
    internal int ScanCount { get; private set; }
    internal bool NativeCrop { get; private set; }
#endif
    internal long SavedBytes => (packed == null ? 0 : (long)Area.Width*Area.Height*4-packed.Length) +
        (Running && !Paused ? 4L*((long)Width*Height-(long)Area.Width*Area.Height) : 0);
    byte[]? packed;
    bool visible, packing;
    PixelFormat format;

    internal void SetStorage(bool eco, bool show)
    {
        Eco = eco;
        visible = show;
        if (show || !eco)
        {
            if (packed == null) return;
            var raw = new byte[Area.Width*Area.Height*4];
            if (!BrotliDecoder.TryDecompress(packed,raw,out var size) || size != raw.Length)
            {
                Detach();
                return;
            }
            Preview = BitmapSource.Create(Area.Width,Area.Height,96,96,format,null,raw,Area.Width*4);
            Preview.Freeze();
            packed = null;
            Notify();
        }
        else PackIdle();
    }

    async void PackIdle()
    {
        if (packing || Running || visible || !Eco || Preview is not { IsFrozen:true } image ||
            image.Format.BitsPerPixel != 32 || image.PixelWidth != Area.Width || image.PixelHeight != Area.Height) return;
        int stride = Area.Width*4, length = stride*Area.Height;
        if (length < 65536 || length > 32*1024*1024) return;
        packing = true;
        try
        {
            var compressed = await Task.Run(() => {
                var pixels = new byte[length];
                image.CopyPixels(pixels,stride,0);
                var output = new byte[length*3/4];
                return BrotliEncoder.TryCompress(pixels,output,out var count,1,20) ? output[..count] : null;
            });
            if (compressed == null || Preview != image || Running || !Eco || visible) return;
            format = image.Format;
            packed = compressed;
            Preview = null;
            Notify();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        finally { packing = false; }
    }
    int sent;
    CancellationTokenSource? run;

    void Notify() => PropertyChanged?.Invoke(this,new(null));

    public void SetArea(int width, int height, Int32Rect area, BitmapSource preview, string text)
    {
        if (Running || area.IsEmpty || area.X < 0 || area.Y < 0 ||
            area.X + area.Width > width || area.Y + area.Height > height) throw new ArgumentException("Invalid capture area");
        Width = width;
        Height = height;
        Area = area;
        sent = 0;
        UpdatePreview(preview,text);
    }

    public void UpdatePreview(BitmapSource preview, string text)
    {
        packed = null;
        Preview = preview;
        Text = text;
        Error = "";
        Notify();
        PackIdle();
    }

    public void Detach()
    {
        Stop();
        packed = null;
        Preview = null;
        Text = Error = "";
        Area = Int32Rect.Empty;
        sent = 0;
        Notify();
    }

    public void Stop() => run?.Cancel();

    public async Task Run(Discord discord, DiscordTarget target, OcrEngine engine, string phrase)
    {
        if (Running || !Attached || !Window.Exists) return;
        using var session = new CancellationTokenSource();
        run = session;
        Skipped = 0;
        sent = 0;
        Error = "";
        Notify();
        try { await Monitor(discord,target,engine,new TextWatch(phrase),session.Token); }
        catch (OperationCanceledException) when (session.IsCancellationRequested) { }
        catch (SizeChangedException)
        {
            Detach();
            Error = "Window resized. Attach again to select a new area.";
        }
        catch (HttpRequestException)
        {
            Error = "Discord delivery failed. Check the webhook and connection.";
            throw;
        }
        catch (OperationCanceledException) { Error = "Capture or delivery timed out. Restore the window and retry."; }
        catch (Exception) { Error = "Capture stopped. Check the game window and OCR language."; }
        finally
        {
            run = null;
            Paused = false;
            Notify();
            PackIdle();
        }
    }

    async Task Monitor(Discord discord, DiscordTarget target, OcrEngine engine, TextWatch watch, CancellationToken token)
    {
        var alert = $"[{Name}] {watch.Phrase}";
        while (Window.Exists)
        {
            token.ThrowIfCancellationRequested();
            if (Window.Minimized)
            {
                if (!Paused) { Paused = true; Notify(); }
                watch.Pause();
                await Task.Delay(500,token);
                continue;
            }

            if (Paused) { Paused = false; Notify(); }
            using var capture = new GameCapture(Window,watching:true);
            if (capture.Width != Width || capture.Height != Height) throw new SizeChangedException();
            try
            {
                while (Window.Exists && !Window.Minimized)
                {
                    token.ThrowIfCancellationRequested();
                    var area = Area;
                    bool compare = Eco, show = visible;
                    (string? Text,BitmapSource? Preview) scan;
                    try { scan = await Task.Run(() => capture.Scan(area,engine,token,compare,show),token); }
                    catch (Exception) when (Window.Minimized && !token.IsCancellationRequested) { break; }
                    token.ThrowIfCancellationRequested();
                    if (!Window.Exists || Window.Minimized) break;
                    if (Preview != scan.Preview)
                    {
                        Preview = scan.Preview;
                        PropertyChanged?.Invoke(this,new(nameof(Preview)));
                    }
                    if (scan.Text != null)
                    {
                        packed = null;
#if DEBUG
                        ScanCount++;
                        NativeCrop = capture.UsingStaging;
#endif
                        if (Text != scan.Text)
                        {
                            Text = scan.Text;
                            PropertyChanged?.Invoke(this,new(nameof(Text)));
                        }
                    }
                    else if (compare) Skipped++;
                    if (watch.ShouldAlert(Text))
                    {
                        bool delivered = await discord.SendForClient(target, alert,
                            () => Attached && Window.Exists && !Window.Minimized && !capture.Resized, token);
                        token.ThrowIfCancellationRequested();
                        if (delivered)
                        {
                            watch.Delivered();
                            sent++;
                            PropertyChanged?.Invoke(this,new(nameof(Counter)));
                        }
                    }
                    await Task.Delay(950,token);
                }
            }
            finally
            {
                // Keep one last image for a stopped client and for re-reading in another language.
                if (Attached && Preview == null && !capture.Resized && capture.Snapshot() is { } last)
                {
                    Preview = last;
                    packed = null;
                    Notify();
                }
            }
        }
    }
}

