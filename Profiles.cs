using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobloxTools;

public record Profile(Guid Id, string Nick, string Label, long UserId = 0, string? DisplayName = null)
{
    public string Name => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName :
        string.IsNullOrWhiteSpace(Label) ? Nick : Label;
    public string Handle => "@" + Nick;
}

public class ProfileStore
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxTools");
    readonly string file;
    internal string Folder=>Path.GetDirectoryName(file)!;
    public Profile[] Items { get; private set; }

    public ProfileStore(string? folder = null)
    {
        file = Path.Combine(folder ?? Root, "profiles.json");
        Items = File.Exists(file) ? JsonSerializer.Deserialize<Profile[]>(File.ReadAllText(file)) ?? throw new JsonException() : [];
        if (Items.Any(p => p == null || !ValidNick(p.Nick) || p.Label == null) ||
            Items.DistinctBy(p => p.Id).Count() != Items.Length) throw new JsonException();
    }

    public static bool ValidNick(string? name) => name != null && Regex.IsMatch(name, @"\A[A-Za-z0-9_]{3,20}\z");

    public void Save(Profile[] next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".new", JsonSerializer.Serialize(next));
        File.Move(file + ".new", file, true);
        Items = next;
    }

}
