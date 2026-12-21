using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace RobloxTools;

// Portable references use Roblox IDs and saved names. WebView2 profile IDs only make sense on this PC.
internal sealed record PortableEntry(string Kind, string Name, long[] Accounts, Workspace? Desk,
    ulong Place, string? Server, string? Restore);

internal sealed record SettingsBackup(int Version, string Theme, string Accent, ulong[] Favorites, PortableEntry[] Items)
{
    const int MaxBytes = 8 * 1024 * 1024;

    internal static SettingsBackup Create(Appearance appearance, ulong[] favorites, SavedEntry[] entries, Profile[] profiles)
    {
        var items = new List<PortableEntry>();
        foreach (var entry in entries.Where(x => x.Link == null))
        {
            var ids = profiles.Where(p => p.UserId > 0 && entry.Members.Contains(p.Id)).Select(p => p.UserId).ToArray();
            if (entry.Quick?.Restore != true && ids.Length == 0) continue;
            var target = entries.FirstOrDefault(x => x.Id == (entry.Desk?.ServerId ?? entry.Quick?.EntryId));
            var desk = entry.Desk is null ? null : entry.Desk with { ServerId = null };
            items.Add(new(entry.Kind, entry.Name, ids, desk, entry.Quick?.Place ?? 0,
                target?.Link != null ? target.Name : null, target?.Desk != null ? target.Name : null));
        }
        return new(1, appearance.Theme.Name, appearance.Hex, favorites, items.ToArray());
    }

    internal void Write(string path)
    {
        Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true });
        if (bytes.Length > MaxBytes) throw new InvalidDataException("This backup exceeds 8 MB.");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    internal static SettingsBackup Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw new InvalidDataException("Choose a backup smaller than 8 MB.");
        var backup = JsonSerializer.Deserialize<SettingsBackup>(stream) ?? throw new FormatException();
        backup.Validate();
        return backup;
    }

    static void CheckText(string text)
    {
        if (InviteLink.LooksPrivate(text) || text.Contains("/webhooks/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Remove private links from names and OCR rules before transferring settings.");
    }

    static void CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 48 || name.Any(char.IsControl) || name.Contains("://"))
            throw new FormatException();
        CheckText(name);
    }

    static bool ValidPlace(ulong id) => id is > 0 and <= 9999999999999999999UL;

    static void CheckWorkspace(Workspace desk)
    {
        if (desk.ServerId != null || desk.Resources is not { Mode: >= 0 and <= 3, Gate: 0 or 70 or 80 or 90,
            Trigger: >= 1 and <= 1048576, Seconds: >= 60 and <= 3600, Limit: >= 0 } ||
            desk.Rules == null || desk.Ping == null || !DiscordPing.TryParse(desk.Ping, out _) ||
            desk.Slots == null) throw new FormatException();
        if (desk.Rules.Length > 0) WatchRule.Validate(desk.Rules);
        foreach (var rule in desk.Rules)
        {
            CheckText(rule.Phrase);
            CheckText(rule.Message);
        }
        foreach (var slot in desk.Slots)
        {
            if (slot?.Areas == null || slot.Areas.Length > OverlayClient.MaxAreas) throw new FormatException();
            var b = slot.Bounds;
            if ((long)b.Right - b.Left is < 1 or > 65536 || (long)b.Bottom - b.Top is < 1 or > 65536 ||
                Math.Abs((long)b.Left) > 1000000 || Math.Abs((long)b.Top) > 1000000) throw new FormatException();
            foreach (var area in slot.Areas)
            {
                if (area == null || area.Width is < 1 or > 65536 || area.Height is < 1 or > 65536 ||
                    string.IsNullOrWhiteSpace(area.Language) || area.Language.Length > 80 ||
                    area.Language != slot.Areas[0].Language || area.Trigger?.Valid == false) throw new FormatException();
                area.ForSize(slot.Areas[0].Width, slot.Areas[0].Height);
            }
        }
    }

    internal Appearance Validate()
    {
        var theme = Appearance.Themes.FirstOrDefault(t => t.Name == Theme);
        if (Version != 1 || theme == null || !Appearance.TryColor(Accent, out var color) ||
            Favorites == null || Favorites.Any(id => !ValidPlace(id)) || Items == null) throw new FormatException();
        foreach (var item in Items)
        {
            if (item?.Accounts == null || item.Accounts.Any(id => id <= 0)) throw new FormatException();
            CheckName(item.Name);
            if (item.Server != null) CheckName(item.Server);
            if (item.Restore != null) CheckName(item.Restore);
            bool valid = item.Kind switch
            {
                "Groups" => item.Accounts.Length > 0 && item.Desk == null && item.Place == 0 && item.Server == null && item.Restore == null,
                "Workspaces" => item.Accounts.Length > 0 && item.Desk != null && item.Place == 0 && item.Restore == null &&
                    (item.Server == null ? ValidPlace(item.Desk.Place) : item.Desk.Place == 0),
                "Quick" when item.Restore != null => item.Accounts.Length == 0 && item.Desk == null && item.Place == 0 && item.Server == null,
                "Quick" => item.Accounts.Length == 1 && item.Desk == null && (item.Server == null ? ValidPlace(item.Place) : item.Place == 0),
                _ => false
            };
            if (!valid) throw new FormatException();
            if (item.Desk != null) CheckWorkspace(item.Desk);
        }
        return new(theme, color);
    }
}

internal sealed record ImportPlan(Appearance Look, SavedEntry[] NewEntries, ulong[] NewGames, int Conflicts, int Missing);

public partial class MainWindow
{
    internal SettingsBackup MakeBackup() => SettingsBackup.Create(Appearance.Load(store.Folder),
        games.Select(g => g.Id).ToArray(), entries, store.Items);

    internal ImportPlan PlanImport(SettingsBackup backup)
    {
        var look = backup.Validate();
        var added = new List<SavedEntry>();
        var byName = new Dictionary<string, SavedEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries) byName[entry.Kind + "/" + entry.Name] = entry;
        var accounts = store.Items.Where(p => p.UserId > 0).ToDictionary(p => p.UserId, p => p.Id);
        int conflicts = 0, missing = 0;
        foreach (var item in backup.Items.OrderBy(x => x.Kind == "Quick"))
        {
            string key = item.Kind + "/" + item.Name;
            if (byName.ContainsKey(key)) { conflicts++; continue; }
            var server = item.Server == null ? null : byName.GetValueOrDefault("Servers/" + item.Server);
            var workspace = item.Restore == null ? null : byName.GetValueOrDefault("Workspaces/" + item.Restore);
            if ((item.Server != null && server == null) || (item.Restore != null && workspace == null) ||
                item.Accounts.Any(id => !accounts.ContainsKey(id)))
            {
                missing++;
                continue;
            }
            var members = item.Accounts.Distinct().Select(id => accounts[id]).ToArray();
            var desk = item.Desk == null ? null : item.Desk with { ServerId = server?.Id };
            var quick = item.Kind == "Quick" ? new QuickTarget(item.Place, server?.Id ?? workspace?.Id, workspace != null) : null;
            var local = new SavedEntry(Guid.NewGuid(), item.Name, members, Desk: desk, Quick: quick);
            byName.Add(key, local);
            added.Add(local);
        }
        return new(look, added.ToArray(), backup.Favorites.Except(games.Select(g => g.Id)).ToArray(), conflicts, missing);
    }

    internal void ApplyImport(ImportPlan plan)
    {
        string root = store.Folder;
        var combined = entries.Concat(plan.NewEntries).ToArray();
        string stage = Directory.CreateDirectory(Path.Combine(root, ".import-" + Guid.NewGuid().ToString("N"))).FullName;
        var replaced = new Stack<string>();
        bool committed = false;
        try
        {
            plan.Look.Save(stage);
            if (plan.NewGames.Length > 0)
                File.WriteAllLines(Path.Combine(stage, "favorites.txt"), games.Select(g => g.Id).Concat(plan.NewGames).Select(id => id.ToString()));
            if (plan.NewEntries.Length > 0) LibraryFile.Save(stage, combined);
            foreach (var file in Directory.GetFiles(stage))
            {
                var target = Path.Combine(root, Path.GetFileName(file));
                if (File.Exists(target)) File.Replace(file, target, file + ".old");
                else File.Move(file, target);
                replaced.Push(target);
            }
            committed = true;
        }
        catch
        {
            while (replaced.TryPop(out var target))
            {
                string old = Path.Combine(stage, Path.GetFileName(target) + ".old");
                if (File.Exists(old)) File.Move(old, target, true);
                else File.Delete(target);
            }
            throw;
        }
        finally
        {
            try
            {
                if (committed)
                    foreach (var file in Directory.GetFiles(stage, "*.old")) File.Delete(file);
                foreach (var name in new[] { "appearance.txt", "favorites.txt", "library.dpapi" })
                {
                    File.Delete(Path.Combine(stage, name));
                    File.Delete(Path.Combine(stage, name + ".new"));
                }
                Directory.Delete(stage);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        entries = combined;
        games.AddRange(plan.NewGames.Select(id => new Favorite(id, $"Place {id}")));
        GameList.Items.Refresh();
        plan.Look.Apply();
        ToolNote.Text = $"Imported {plan.NewEntries.Length} entries and {plan.NewGames.Length} favorites. Theme applied.";
    }

    bool BackupAvailable()
    {
        if (!libraryError) return LoadGames();
        ToolNote.Text = "Cannot read the saved library. Check library.dpapi before transferring settings.";
        return false;
    }

    void ExportSettings(object sender, RoutedEventArgs e)
    {
        if (!BackupAvailable()) return;
        var picker = new SaveFileDialog { Filter = "JSON files|*.json", FileName = "RobloxTools-settings.json", DefaultExt = ".json" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            MakeBackup().Write(picker.FileName);
            ToolNote.Text = "Settings exported.";
        }
        catch (InvalidDataException ex) { ToolNote.Text = ex.Message; }
        catch (Exception) { ToolNote.Text = "Export failed. Check your saved settings and file location."; }
    }

    void ImportSettings(object sender, RoutedEventArgs e)
    {
        if (!BackupAvailable()) return;
        var picker = new OpenFileDialog { Filter = "JSON files|*.json", DefaultExt = ".json" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var plan = PlanImport(SettingsBackup.Read(picker.FileName));
            Dialog("Import settings?", $"Apply {plan.Look.Theme.Name} {plan.Look.Hex} and add {plan.NewGames.Length} favorites and {plan.NewEntries.Length} entries.\n\n" +
                $"Skipped · {plan.Conflicts} existing names, {plan.Missing} missing dependencies. Link accounts or save matching servers and import again to recover skipped entries.",
                "Import", () => {
                    try { ApplyImport(plan); }
                    catch (Exception)
                    {
                        Error.Text = "Could not import settings. Check the app data folder and retry.";
                        Error.Visibility = Visibility.Visible;
                        return Task.FromResult(false);
                    }
                    return Task.FromResult(true);
                });
        }
        catch (InvalidDataException ex) { ToolNote.Text = ex.Message; }
        catch (Exception) { ToolNote.Text = "Choose a valid RobloxTools settings backup."; }
    }
}
