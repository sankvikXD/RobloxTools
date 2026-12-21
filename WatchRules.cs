using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace RobloxTools;

internal record WatchRule(string Phrase, string Message = "", string Ping = "", int Cooldown = 0)
{
    public const int Limit = 12;
    internal static WatchRule[] Validate(IEnumerable<WatchRule> source)
    {
        var rules = new List<WatchRule>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in source)
        {
            int n = rules.Count + 1;
            if (n > Limit || row?.Phrase == null || row.Message == null || row.Ping == null ||
                row.Phrase.Length > 256 || row.Message.Length > 256 || row.Ping.Length > 64 ||
                string.IsNullOrWhiteSpace(row.Phrase))
                throw new FormatException($"Rule {n} needs a phrase. Use up to 256 characters per phrase or message.");
            var phrase = new TextWatch(row.Phrase).Phrase;
            if (!seen.Add(phrase)) throw new FormatException($"Rule {n} repeats another phrase.");
            if (!DiscordPing.TryParse(row.Ping, out _)) throw new FormatException($"Check the ping in rule {n}. Use a user ID, role:ID or leave it blank.");
            if (row.Cooldown is <0 or >86400) throw new FormatException($"Rule {n} needs a cooldown from 0 to 86400 seconds.");
            rules.Add(new(phrase,row.Message.Trim(),row.Ping.Trim(),row.Cooldown));
        }
        if (rules.Count == 0) throw new FormatException("Add a phrase first.");
        return rules.ToArray();
    }

    internal (TextWatch Watch,DiscordTarget? Target,string Alert) Create(Uri? hook,string name)
    {
        if (!DiscordPing.TryParse(Ping,out var ping)) throw new FormatException();
        return (new(Phrase,Cooldown),hook==null ? null : new(hook,ping),$"[{name}] {(Message.Length == 0 ? Phrase : Message)}");
    }
}

internal record WatchRegion(int Width,int Height,int X,int Y,int W,int H,string Language,bool Numeric=false,NumberRule? Trigger=null)
{
    internal Int32Rect ForSize(int width,int height)
    {
        if (width != Width || height != Height || X < 0 || Y < 0 || W <= 0 || H <= 0 ||
            X > width-W || Y > height-H) throw new FormatException("Window size changed. Select the area again.");
        return new(X,Y,W,H);
    }
}

internal record WatchPreset(WatchRule[] Rules, WatchRegion? Region,WatchRegion[]? Additional=null)
{
    internal static string FileName(string root,ulong place) => Path.Combine(root,"Presets",place+".dpapi");
    internal void Save(string root,ulong place)
    {
        var path = FileName(root,place);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = JsonSerializer.SerializeToUtf8Bytes(this);
        try
        {
            File.WriteAllBytes(path+".new",ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser));
            File.Move(path+".new",path,true);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static WatchPreset Load(string root,ulong place)
    {
        var path = FileName(root,place);
        if (!File.Exists(path)) throw new FormatException("No preset saved for this place.");
        var data = ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
        try
        {
            var preset = JsonSerializer.Deserialize<WatchPreset>(data);
            if (preset?.Rules == null) throw new FormatException("Invalid preset.");
            if (preset.Additional is { Length: >0 } list && (preset.Region==null ||
                list.Length>=OverlayClient.MaxAreas || list.Any(r=>r==null || r.Language!=preset.Region.Language)))
                throw new FormatException("Invalid preset regions.");
            if (preset.Region?.Trigger?.Valid==false || (preset.Additional??[]).Any(r=>r.Trigger?.Valid==false))
                throw new FormatException("Invalid number trigger.");
            if (preset.Rules.Length==0 && preset.Region?.Numeric==true &&
                (preset.Additional??[]).All(r=>r.Numeric)) return preset;
            return preset with { Rules = WatchRule.Validate(preset.Rules) };
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
}
