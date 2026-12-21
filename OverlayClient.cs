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
    internal const int MaxAreas=4;
    internal readonly List<TrackedRegion> Regions=[];
    internal int Viewed;
    public Int32Rect Area => Regions.Count==0 ? Int32Rect.Empty : Regions[0].Area;
    public bool Attached => !Area.IsEmpty;
    public bool Running => run != null;
    public bool Paused { get; private set; }
    public string State => Error.Length > 0 ? "Needs attention" :
        Running ? Paused ? "Paused" : "Watching" : Attached ? "Attached" : "Detached";
    public string Color => Error.Length > 0 ? "#FFB294" :
        Running ? Paused ? "#E9BF84" : "#86DDB1" : Attached ? "#84BCEE" : "#878B95";
    public string ActionLabel => Attached ? "Detach" : "Attach";
    public string Text { get; private set; } = "";
    public string RegionName => !Attached ? Name : $"{Name}  ·  {(Regions[0].Numeric ? "Number" : "Text")}" +
        (Regions.Count>1 ? $" +{Regions.Count-1}" : "");
    public string Counter => $"Alerts: {matchCount}";
    public string Error { get; private set; } = "";
    public BitmapSource? Preview { get; private set; }
    internal bool Eco;
    internal int ScanDelay = 950;
    internal long Skipped { get; private set; }
    internal ClientStats Stats { get; } = new($"Client {number}");
#if DEBUG
    internal int ScanCount { get; private set; }
    internal bool NativeCrop { get; private set; }
#endif
    internal long SavedBytes => (packed == null ? 0 : (long)Area.Width*Area.Height*4-packed.Length) +
        (Running && !Paused ? 4L*(Math.Max(0,(long)Width*Height-Regions.Sum(r=>(long)r.Area.Width*r.Area.Height))) : 0);
    byte[]? packed;
    bool visible, packing;
    PixelFormat format;

    internal void SetStorage(bool eco, bool show)
    {
        Eco = eco;
        visible = show;
        if (Running) return;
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
    int matchCount;
    CancellationTokenSource? run;

    void Notify() => PropertyChanged?.Invoke(this,new(null));

    public void SetArea(int width, int height, Int32Rect area, BitmapSource preview, string text)
    {
        if (Running || area.IsEmpty || area.X < 0 || area.Y < 0 ||
            area.X + area.Width > width || area.Y + area.Height > height) throw new ArgumentException("Invalid capture area");
        var first=new TrackedRegion(area,preview,text,Regions.FirstOrDefault()?.Numeric==true);
        if (first.Tracker!=null) first.Tracker.Rule=Regions[0].Tracker!.Rule;
        ReplaceRegions(width,height,width==Width && height==Height ? [first,..Regions.Skip(1)] : [first]);
    }

    internal void ReplaceRegions(int width,int height,List<TrackedRegion> items)
    {
        if (Running || items.Count is <1 or >MaxAreas) throw new InvalidOperationException();
        foreach (var r in items)
            if (r.Area.X<0 || r.Area.Y<0 || r.Area.Width<=0 || r.Area.Height<=0 ||
                r.Area.X>width-r.Area.Width || r.Area.Y>height-r.Area.Height) throw new ArgumentException();
        var preview=items[0].Preview ?? throw new InvalidOperationException();
        Width=width;
        Height=height;
        Regions.Clear();
        Regions.AddRange(items);
        Viewed=0;
        items[0].Preview=null;
        matchCount=0;
        UpdatePreview(preview,items[0].Text);
    }

    public void UpdatePreview(BitmapSource preview, string text)
    {
        packed = null;
        Preview = preview;
        Text = text;
        Regions[0].Text=text;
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
        Regions.Clear();
        Viewed=0;
        matchCount = 0;
        Notify();
    }

    public void Stop() => run?.Cancel();

    public async Task Run(Discord discord, Uri? hook, OcrEngine engine, WatchRule[] rules,AlertOptions? options=null)
    {
        if (Running || !Attached || !Window.Exists) return;
        using var session = new CancellationTokenSource();
        run = session;
        Skipped = 0;
        matchCount = 0;
        Error = "";
        Notify();
        Stats.Clock.Start();
        var regions=Regions.ToArray();
        foreach (var region in regions) region.Tracker?.Reset();
        try { await Monitor(discord,hook,engine,rules,regions,options??new(),session.Token); }
        catch (OperationCanceledException) when (session.IsCancellationRequested) { }
        catch (SizeChangedException)
        {
            Detach();
            Error = "Window resized. Attach again to select a new area.";
        }
        catch (OperationCanceledException) { Error = "Capture or delivery timed out. Restore the window and retry."; }
        catch (Exception) { Error = "Capture stopped. Check the game window and OCR language."; }
        finally
        {
            foreach (var region in regions) region.Tracker?.Active.Stop();
            Stats.Clock.Stop();
            run = null;
            Paused = false;
            Notify();
            PackIdle();
        }
    }

    async Task Monitor(Discord discord,Uri? hook,OcrEngine engine,WatchRule[] rules,TrackedRegion[] regions,
        AlertOptions options,CancellationToken token)
    {
        var areas=regions.Select(r=>r.Area).ToArray();
        int numbers=0;
        for (int i=0;i<regions.Length;i++) if (regions[i].Numeric) numbers|=1<<i;
        var alerts=regions.Select((region,i)=>rules.Where(_=>!region.Numeric)
            .Select(rule=>rule.Create(hook,areas.Length==1 ? Name : $"{Name} · Region {i+1}")).ToArray()).ToArray();
        bool offline=false;
        while (Window.Exists)
        {
            token.ThrowIfCancellationRequested();
            if (Window.Minimized)
            {
                if (!Paused)
                {
                    Paused=true;
                    Stats.Clock.Stop();
                    foreach (var region in regions) region.Tracker?.Active.Stop();
                    foreach (var group in alerts) foreach (var alert in group) alert.Watch.Pause();
                    Notify();
                }
                await Task.Delay(500,token);
                continue;
            }

            if (Paused) { Paused=false; Stats.Clock.Start(); Notify(); }
            using var capture=new GameCapture(Window,watching:true);
            if (capture.Width!=Width || capture.Height!=Height) throw new SizeChangedException();
            using var batch=CancellationTokenSource.CreateLinkedTokenSource(token);
            var pending=new Dictionary<object,Task>();
            void Publish(object key,MatchEntry entry,DiscordTarget? target,byte[]? image=null)
            {
                if (target!=null)
                {
                    if (offline) entry.Status="Offline";
                    else if (pending.TryGetValue(key,out var prior) && !prior.IsCompleted) entry.Status="Busy";
                    else pending[key]=Deliver(target,entry,image);
                }
                options.Record?.Invoke(entry);
                options.Notify?.Invoke(entry.Message);
                matchCount++;
                Stats.Alerts++;
                PropertyChanged?.Invoke(this,new(nameof(Counter)));
            }
            bool Valid()=>!batch.IsCancellationRequested && Attached && Window.Exists && !Window.Minimized && !capture.Resized;

            async Task Deliver(DiscordTarget target,MatchEntry entry,byte[]? image)
            {
                try
                {
                    entry.Status="Queued";
                    while (!offline && Valid())
                    {
                        if (await discord.SendForClient(target,entry.Message,()=>!offline && Valid(),batch.Token,image))
                        {
                            entry.Status="Sent";
                            return;
                        }
                        // A 429 leaves the shared sender on cooldown. Retry this match only.
                    }
                    entry.Status="Canceled";
                }
                catch (OperationCanceledException) when (batch.IsCancellationRequested) { entry.Status="Canceled"; }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
                {
                    entry.Status="Failed";
                    if (!Attached || token.IsCancellationRequested) return;
                    offline=true;
                    Error="Discord paused for this client. Local tracking continues. Check the webhook and restart.";
                    Notify();
                }
            }

            try
            {
                while (Window.Exists && !Window.Minimized)
                {
                    token.ThrowIfCancellationRequested();
                    bool compare=Eco;
                    int show=visible ? Viewed : -1;
                    int confirm=0;
                    for (int i=0;i<regions.Length;i++)
                        if (regions[i].Tracker?.Confirming==true) confirm|=1<<i;
                    GameCapture.ScanResult[] scans;
                    try { scans=await Task.Run(()=>capture.Scan(areas,engine,token,compare,show,numbers,confirm),token); }
                    catch (Exception) when (Window.Minimized && !token.IsCancellationRequested) { break; }
                    token.ThrowIfCancellationRequested();
                    if (capture.Resized) throw new SizeChangedException();
                    if (!Valid()) break;
                    packed=null;
                    for (int i=0;i<regions.Length;i++)
                    {
                        var region=regions[i];
                        var scan=scans[i];
                        if (i==0)
                        {
                            if (Preview!=scan.Preview)
                            {
                                Preview=scan.Preview;
                                PropertyChanged?.Invoke(this,new(nameof(Preview)));
                            }
                            if (scan.Text!=null && Text!=scan.Text)
                            {
                                Text=scan.Text;
                                PropertyChanged?.Invoke(this,new(nameof(Text)));
                            }
                        }
                        else region.Preview=scan.Preview;
                        if (scan.Text!=null)
                        {
                            region.Text=scan.Text;
                            Stats.Scans++;
#if DEBUG
                            ScanCount++;
                            NativeCrop=capture.UsingStaging;
#endif
                        }
                        else if (compare) { Skipped++; Stats.Skips++; }
                        if (region.Tracker is {} tracker)
                        {
                            tracker.Read(region.Text);
                            if (tracker.CheckAlerts(tracker.Active.Elapsed) is string notice && Valid())
                            {
                                var match=new MatchEntry($"[{Name} · Region {i+1}] {notice}","Number trigger");
                                Publish(tracker,match,hook==null ? null : new(hook,options.NumberPing));
                            }
                            continue;
                        }
                        byte[]? image=null;
                        foreach (var (watch,target,message) in alerts[i])
                        {
                            if (pending.TryGetValue(watch,out var post) && post.IsCompleted)
                            {
                                pending.Remove(watch);
                                await post;
                            }
                            if (!watch.ShouldAlert(region.Text) || pending.ContainsKey(watch)) continue;
                            if (!Valid()) break;
                            watch.Delivered();
                            var entry=new MatchEntry(message,watch.Phrase);
                            if (image==null && (options.KeepCrop || (options.UploadCrop && target!=null && !offline)))
                            {
                                try
                                {
                                    var crop=capture.Snapshot(i)!;
                                    image=await Task.Run(()=>MatchEntry.Encode(crop),token);
                                }
                                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                    NotSupportedException or System.Runtime.InteropServices.COMException) { }
                                if (!Valid()) { watch.Retry(); break; }
                            }
                            if (options.KeepCrop) entry.Image=image;
                            Publish(watch,entry,target,options.UploadCrop ? image : null);
                        }
                    }
                    await Task.Delay(ScanDelay,token);
                }
            }
            finally
            {
                batch.Cancel();
                await Task.WhenAll(pending.Values);
                if (Attached && !capture.Resized)
                {
                    Preview ??= capture.Snapshot();
                    if (Preview!=null) packed=null;
                    for (int i=1;i<regions.Length;i++)
                        regions[i].Preview ??= capture.Snapshot(i);
                    Notify();
                }
            }
        }
    }
}

