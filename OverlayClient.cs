using System.ComponentModel;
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
        Preview = preview;
        Text = text;
        Error = "";
        Notify();
    }

    public void Detach()
    {
        Stop();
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
            using var capture = new GameCapture(Window);
            if (capture.Width != Width || capture.Height != Height) throw new SizeChangedException();
            BitmapSource? lastFrame = null;
            while (Window.Exists && !Window.Minimized)
            {
                token.ThrowIfCancellationRequested();
                BitmapSource frame;
                var area = Area;
                try { frame = await Task.Run(() => capture.Read(area,token),token); }
                catch (Exception) when (Window.Minimized && !token.IsCancellationRequested) { break; }
                if (frame != lastFrame)
                {
                    var text = await Task.Run(() => Recognition.Read(frame,engine),token);
                    token.ThrowIfCancellationRequested();
                    if (!Window.Exists || Window.Minimized) break;
                    lastFrame = frame;
                    Preview = frame;
                    Text = text;
                    PropertyChanged?.Invoke(this,new(nameof(Preview)));
                    PropertyChanged?.Invoke(this,new(nameof(Text)));
                }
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
    }
}
