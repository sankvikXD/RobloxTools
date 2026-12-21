using System.Windows;
using System.Windows.Controls;

namespace RobloxTools;

internal sealed record QuickTarget(ulong Place, Guid? EntryId = null, bool Restore = false);
internal sealed record LaunchChoice(string Label, QuickTarget Target);

public partial class MainWindow
{
    QuickTarget? destination;

    void SelectOneProfile(object sender, RoutedEventArgs e)
    {
        foreach (CheckBox check in MemberRows.Children)
            if (check != sender) check.IsChecked = false;
    }

    string ShortcutDescription(SavedEntry entry)
    {
        var target = entry.Quick!;
        var linked = entries.FirstOrDefault(x => x.Id == target.EntryId);
        if (target.Restore) return "Workspace · " + linked?.Name;
        var profile = store.Items.FirstOrDefault(p => entry.Members.Contains(p.Id));
        if (profile == null) return "Edit to select an account";
        return profile.Handle + " · " + (linked?.Name ?? $"Place {target.Place}");
    }

    void PrepareDestinations(SavedEntry? item)
    {
        var choices = new List<LaunchChoice>();
        QuickTarget? current = null;
        if (selectedServer != null) current = new(0, selectedServer.Id);
        else if (!InviteLink.LooksPrivate(Place.Text))
        {
            try
            {
                ulong id = PlayerLauncher.ParsePlace(Place.Text);
                if (id > 0) current = new(id);
            }
            catch (FormatException) { }
        }
        var initial = item?.Quick ?? current;
        if (LoadGames())
            foreach (var game in games)
                choices.Add(new("Favorite · " + game.Name, new(game.Id)));
        foreach (var target in new[] { initial, current })
            if (target is { Place: > 0 } && !choices.Any(c => c.Target == target))
                choices.Insert(0, new($"Place {target.Place}", target));
        foreach (var entry in entries)
        {
            if (entry.Link != null) choices.Add(new("Server · " + entry.Name, new(0, entry.Id)));
            if (entry.Desk != null) choices.Add(new("Workspace · " + entry.Name, new(0, entry.Id, true)));
        }
        DestinationList.ItemsSource = choices;
        SetDestination(choices.FirstOrDefault(c => c.Target == initial));
    }

    void RefreshDestinationNames()
    {
        if (DestinationList.ItemsSource is not List<LaunchChoice> choices) return;
        var names = games.ToDictionary(g => g.Id, g => g.Name);
        for (int i = 0; i < choices.Count; i++)
        {
            var option = choices[i];
            if (!names.TryGetValue(option.Target.Place, out var name)) continue;
            choices[i] = option with { Label = "Favorite · " + name };
            if (option.Target == destination) SetDestination(choices[i]);
        }
        DestinationList.Items.Refresh();
    }

    void PickDestination(object sender, RoutedEventArgs e)
    {
        if (DestinationList.Items.Count == 0)
        {
            ToolNote.Text = "Select a game in Accounts, add a favorite or save a server or workspace first.";
            return;
        }
        RefreshDestinationNames();
        DestinationPopup.IsOpen = true;
    }

    internal void ChooseDestination(object sender, RoutedEventArgs e)
    {
        DestinationPopup.IsOpen = false;
        SetDestination((LaunchChoice)((Button)sender).DataContext);
    }

    void SetDestination(LaunchChoice? choice)
    {
        destination = choice?.Target;
        DestinationButton.Content = "▾   " + (choice?.Label ?? "Choose destination");
        DestinationButton.ToolTip = choice?.Label;
        bool restore = destination?.Restore == true;
        MemberScroll.Visibility = ShowIf(!restore);
        QuickHint.Text = restore ? "Restores the workspace and its selected accounts after confirmation." : "Play as";
    }

    internal void RunShortcut(SavedEntry shortcut)
    {
        if (launching || busy || Modal.Visibility == Visibility.Visible || shortcut.Quick is not {} target) return;
        var linked = entries.FirstOrDefault(x => x.Id == target.EntryId);
        if (target.Restore)
        {
            if (linked?.Desk == null) { ToolNote.Text = "Select a workspace for this shortcut."; return; }
            ApplyEntry(linked);
            return;
        }
        var profile = store.Items.FirstOrDefault(p => shortcut.Members.Contains(p.Id));
        if (profile == null) { ToolNote.Text = "Edit the shortcut to select a linked account."; return; }
        if (target.EntryId != null && linked?.Link == null)
        {
            ToolNote.Text = "Select a server for this shortcut.";
            return;
        }
        SetServer(linked);
        if (linked == null) Place.Text = target.Place.ToString();
        filterId = null;
        Search.Clear();
        CloseTools(this, new());
        StartProfile(profile);
    }
}
