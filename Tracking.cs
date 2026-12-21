using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobloxTools;

internal sealed class TrackedRegion(Int32Rect area,BitmapSource? preview,string text,bool numeric)
{
    internal Int32Rect Area { get; }=area;
    internal BitmapSource? Preview=preview;
    internal string Text=text;
    internal bool Numeric=>Tracker!=null;
    internal NumberTracker? Tracker { get; }=numeric ? new() : null;
}

internal sealed record NumberRule(decimal? Target=null,bool Below=false,int IdleMinutes=0)
{
    internal bool Enabled=>Target!=null || IdleMinutes>0;
    internal bool Valid=>IdleMinutes is >=0 and <=1440 && (Target==null || Math.Abs(Target.Value)<=1e21m);
}

internal sealed class NumberTracker
{
    // Reject mixed readings such as "123 / 200" or a total next to a rate.
    static readonly Regex valuePattern=new(
        @"^\s*[^\d+\-.,/]*?(?<num>[+\-]?[0-9]+(?:[.,' \u00a0\u202f][0-9]+)*)\s*(?<scale>[kKmMbBtT]?)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    internal static decimal? Parse(string text)
    {
        if (text.Length>128) return null;
        // Windows OCR sometimes separates the thousands punctuation into words.
        text=Regex.Replace(text,@"(?<=[0-9])\s*([.,'])\s*(?=[0-9])","$1");
        var match=valuePattern.Match(text);
        if (!match.Success) return null;
        string raw=match.Groups["num"].Value.TrimStart('+','-');
        string sign=match.Groups["num"].Value.StartsWith('-') ? "-" : "";
        int separator=raw.LastIndexOfAny([',','.']);
        string fraction="";
        if (separator>=0 && raw.Length-separator-1!=3)
        {
            fraction="."+raw[(separator+1)..];
            if (fraction.Length>7 || raw[..separator].Contains(raw[separator])) return null;
            raw=raw[..separator];
        }
        var groups=raw.Split([',','.',' ',(char)39,'\u00a0','\u202f']);
        if (groups.Length>1 && (groups[0].Length>3 || groups.Skip(1).Any(g=>g.Length!=3))) return null;
        if (!decimal.TryParse(sign+string.Concat(groups)+fraction,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out var number) || Math.Abs(number)>1e18m) return null;
        decimal factor=(match.Groups["scale"].Value.ToUpperInvariant() switch {
            "K"=>1000m,"M"=>1000000m,"B"=>1000000000m,"T"=>1000000000000m,_=>1m });
        return Math.Abs(number)<=1e21m/factor ? number*factor : null;
    }

    static readonly string[] suffixes=["","K","M","B","T","Qa","Qi","Sx","Sp"];
    internal static string Compact(decimal number)
    {
        int unit=0;
        while (Math.Abs(number)>=999.995m && unit<suffixes.Length-1)
        {
            number/=1000m;
            unit++;
        }
        return number.ToString("0.##",CultureInfo.InvariantCulture)+suffixes[unit];
    }

    decimal? candidate;
    int consecutive;
    readonly Queue<decimal> steps=new();
    internal bool Confirming=>candidate.HasValue;
    internal bool Ready=>Current!=null && Active.Elapsed.TotalSeconds>=1;
    internal string RateLabel(int seconds)=>Ready ? Compact(Rate(seconds)) : "—";

    internal NumberRule Rule { get; set; }=new();
    bool reached,idle;
    decimal? lastValue;
    TimeSpan? lastTime;
    TimeSpan stalled;

    // Active time excludes minimized windows. Unreadable samples break the
    // measured interval so a failed scan cannot masquerade as confirmed idle.
    internal string? CheckAlerts(TimeSpan now)
    {
        if (!Rule.Enabled) return null;
        if (Invalid || Confirming || Current is not decimal value)
        {
            lastTime=null;
            return null;
        }
        if (lastValue==null || value>lastValue)
        {
            stalled=TimeSpan.Zero;
            idle=false;
        }
        else if (lastTime.HasValue && now>lastTime.Value) stalled+=now-lastTime.Value;
        lastTime=now;
        lastValue=value;
        string? message=null;
        if (!reached && Rule.Target is decimal threshold && (Rule.Below ? value<=threshold : value>=threshold))
        {
            reached=true;
            message=$"Target reached · {value:#,0.######} {(Rule.Below ? "≤" : "≥")} {threshold:#,0.######}";
        }
        if (!idle && Rule.IdleMinutes>0 && stalled.TotalMinutes>=Rule.IdleMinutes)
        {
            idle=true;
            message=(message==null ? "" : message+" · ")+$"No gain for {Rule.IdleMinutes} min · current {value:#,0.######}";
        }
        return message;
    }

    internal decimal? Current { get; private set; }
    internal decimal Start { get; private set; }
    internal decimal Net=>(Current??0)-Start;
    internal readonly Stopwatch Active=new();
    internal readonly Queue<decimal> Samples=new();
    internal bool Invalid { get; private set; }
    internal decimal Rate(int seconds) => Active.Elapsed.TotalSeconds<1 ? 0 : Net*seconds/(decimal)Active.Elapsed.TotalSeconds;

    internal void Read(string text)
    {
        decimal? value=Parse(text);
        Invalid=value==null;
        if (value==null) { candidate=null; consecutive=0; return; }
        if (Current is not decimal previous) Start=value.Value;
        else
        {
            decimal delta=Math.Abs(value.Value-previous);
            decimal magnitude=Math.Abs(previous);
            // Reject one-frame spikes in either direction. A genuine purchase or
            // payout should persist into the next independently recognized crop.
            decimal limit=Math.Max(10m,magnitude*.15m);
            if (steps.Count>=5)
                limit=Math.Min(limit,Math.Max(Math.Max(10m,magnitude*.005m),steps.Order().ElementAt(steps.Count/2)*10));
            if (delta>limit)
            {
                // A rapidly growing counter starting at zero may never repeat a value.
                // Accept three readings on the same side if the latest step is plausible.
                if (candidate==null || Math.Sign(candidate.Value-previous)!=Math.Sign(value.Value-previous))
                    consecutive=0;
                consecutive++;
                decimal tolerance=consecutive>=3 ? delta*.5m : Math.Min(delta*.25m,Math.Abs(value.Value)*.02m);
                if (candidate is not decimal pending || Math.Abs(value.Value-pending)>Math.Max(1m,tolerance))
                {
                    candidate=value;
                    return;
                }
                steps.Clear();
            }
            else if (delta>0)
            {
                steps.Enqueue(delta);
                if (steps.Count>9) steps.Dequeue();
            }
        }
        candidate=null;
        consecutive=0;
        Current=value;
        Active.Start();
        Samples.Enqueue(value.Value);
        if (Samples.Count>120) Samples.Dequeue();
    }

    internal void Reset()
    {
        reached=idle=false;
        lastTime=null;
        lastValue=null;
        stalled=TimeSpan.Zero;
        Samples.Clear();
        steps.Clear();
        candidate=null;
        consecutive=0;
        Active.Reset();
        Start=0;
        Current=null;
        Invalid=false;
    }
}

internal sealed record AlertOptions(bool KeepCrop=false,bool UploadCrop=false,Action<string>? Notify=null,
    Action<MatchEntry>? Record=null,DiscordPing? NumberPing=null);

internal sealed class MatchEntry(string message,string phrase) : INotifyPropertyChanged
{
    public DateTime Time { get; }=DateTime.Now;
    public string Message { get; }=message;
    public string Phrase { get; }=phrase;
    public event PropertyChangedEventHandler? PropertyChanged;
    string status="Local";
    public string Status
    {
        get=>status;
        set { status=value; PropertyChanged?.Invoke(this,new(nameof(Status))); }
    }
    internal byte[]? Image;
    internal static byte[] Encode(BitmapSource crop)
    {
        double scale=960d/Math.Max(crop.PixelWidth,crop.PixelHeight);
        if (scale<1) crop=new TransformedBitmap(crop,new ScaleTransform(scale,scale));
        var jpeg=new JpegBitmapEncoder { QualityLevel=84 };
        jpeg.Frames.Add(BitmapFrame.Create(crop));
        using var buffer=new MemoryStream();
        jpeg.Save(buffer);
        return buffer.ToArray();
    }
    internal BitmapSource? Decode()
    {
        if (Image==null) return null;
        using var buffer=new MemoryStream(Image,false);
        return BitmapFrame.Create(buffer,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
    }
}
