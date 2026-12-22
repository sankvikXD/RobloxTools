using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RobloxTools;

internal static class InviteLink
{
    internal static bool LooksPrivate(string text)=>text.Contains("privateServerLinkCode",StringComparison.OrdinalIgnoreCase) ||
        text.Contains("/share?",StringComparison.OrdinalIgnoreCase) || text.Contains("/share/",StringComparison.OrdinalIgnoreCase);

    internal static string Normalize(string input)
    {
        if (input.Length>2048 || !Uri.TryCreate(input.Trim(),UriKind.Absolute,out var uri) ||
            uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length!=0 ||
            uri.Host is not ("roblox.com" or "www.roblox.com")) throw new FormatException();
        var query=System.Web.HttpUtility.ParseQueryString(uri.Query);
        string Token(string key)
        {
            var value=query[key]??"";
            if (!Regex.IsMatch(value,@"\A[a-zA-Z0-9_-]{8,256}\z")) throw new FormatException();
            return value;
        }
        if (uri.AbsolutePath.TrimEnd('/').Equals("/share",StringComparison.OrdinalIgnoreCase) &&
            string.Equals(query["type"],"Server",StringComparison.OrdinalIgnoreCase))
            return $"https://www.roblox.com/share?code={Token("code")}&type=Server";
        var id=PlayerLauncher.ParsePlace(uri.GetLeftPart(UriPartial.Path));
        return $"https://www.roblox.com/games/{id}?privateServerLinkCode={Token("privateServerLinkCode")}";
    }
}

internal sealed record SavedEntry(Guid Id,string Name,Guid[] Members,string? Link=null,Workspace? Desk=null,QuickTarget? Quick=null)
{
    internal string Kind=>Quick!=null ? "Quick" : Link!=null ? "Servers" : Desk!=null ? "Workspaces" : "Groups";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Action=>Desk!=null || Quick?.Restore==true ? "Restore" : Quick!=null ? "Play" : Link!=null ? "Select" : "Show";
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ShortcutInfo { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Info=>ShortcutInfo ?? (Link!=null ? "Private invite" : (Members.Length==1 ? "1 account" : $"{Members.Length} accounts")+
        (Desk==null ? "" : Desk.Slots.Length==1 ? " · 1 window" : $" · {Desk.Slots.Length} windows"));
}

internal static class LibraryFile
{
    const string FileName="library.dpapi";
    internal static SavedEntry[] Read(string root)
    {
        string path=Path.Combine(root,FileName);
        if (!File.Exists(path)) return [];
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
        try
        {
            var data=JsonSerializer.Deserialize<SavedEntry[]>(bytes)??throw new FormatException();
            foreach (var item in data)
            {
                if (item.Members==null || string.IsNullOrWhiteSpace(item.Name) ||
                    item.Link!=null && InviteLink.Normalize(item.Link)!=item.Link) throw new FormatException();
            }
            return data;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static void Save(string root,SavedEntry[] items)
    {
        string path=Path.Combine(root,FileName);
        Directory.CreateDirectory(root);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(items);
        try
        {
            File.WriteAllBytes(path+".new",ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
            File.Move(path+".new",path,true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}

public partial class MainWindow
{
    SavedEntry[] entries=[];
    SavedEntry? selectedServer,editingEntry;
    Guid? filterId;
    bool libraryError;
    string section="Games";
    CancellationTokenSource? searchRequest;

    void InitLibrary()
    {
        try { entries=LibraryFile.Read(store.Folder); }
        catch (Exception) { libraryError=true; }
    }

    internal void OpenTools(object sender,RoutedEventArgs e)
    {
        section=(string)((Button)sender).Tag;
        searchRequest?.Cancel();
        ToolsPanel.Visibility=Visibility.Visible;
        Library.Visibility=Empty.Visibility=Visibility.Collapsed;
        foreach (Button button in ToolTabs.Children)
        {
            bool active = (string)button.Tag == section;
            button.SetResourceReference(ForegroundProperty, active ? "accent" : "muted");
            if (active) button.SetResourceReference(BackgroundProperty, "selection");
            else button.ClearValue(BackgroundProperty);
        }
        ToolSection.Text = section switch {
            "Quick" => "Quick Launch", "Games" => "Game search", "Servers" => "Private servers",
            "Backup" => "Settings backup", _ => section
        };
        AnimateView(ToolBody);
        Discovery.Visibility=ShowIf(section=="Games");
        CollectionPanel.Visibility=ShowIf(section is not ("Games" or "Backup"));
        BackupPanel.Visibility=ShowIf(section=="Backup");
        DestinationPopup.IsOpen=false;
        DestinationPanel.Visibility=QuickHint.Visibility=ShowIf(section=="Quick");
        MemberScroll.Visibility=Visibility.Visible;
        InvitePanel.Visibility=ShowIf(section=="Servers");
        MemberPanel.Visibility=ShowIf(section!="Servers");
        ClearFilter.Visibility=ShowIf(section=="Groups");
        WorkspaceHint.Visibility=ShowIf(section=="Workspaces");
        ResetGroup.Visibility=ShowIf(section=="Groups");
        if (section=="Backup")
        {
            Invite.Clear();
            ToolNote.Text="Account sessions, webhook URLs and private invitation links stay on this PC.";
            return;
        }
        if (section=="Games")
        {
            ToolNote.Text="Search by name. Check the creator before selecting a game.";
            Query.Focus();
            return;
        }
        RefreshEntries();
        ShowCollection();
        if (section=="Quick" && loadedGames)
            foreach (var game in games.Where(g=>g.Name==$"Place {g.Id}").ToArray()) _=LoadCover(game);
    }

    internal void CloseTools(object sender,RoutedEventArgs e)
    {
        DestinationPopup.IsOpen=false;
        searchRequest?.Cancel();
        Invite.Clear();
        editingEntry=null;
        ToolsPanel.Visibility=Visibility.Collapsed;
        Refresh();
    }

    void RefreshEntries()
    {
        var visible=entries.Where(x=>x.Kind==section).ToArray();
        if (section=="Quick")
            foreach (var item in visible) item.ShortcutInfo=ShortcutDescription(item);
        EntryRows.ItemsSource=visible;
        CollectionTitle.Text=$"Saved  ·  {visible.Length}";
        SaveEntryButton.IsEnabled=!libraryError;
    }

    void ShowCollection()
    {
        FillEntry(null);
        SavedList.Visibility=ShowIf(EntryRows.HasItems);
        EntryEditor.Visibility=ShowIf(!EntryRows.HasItems);
    }

    void CancelEntry(object sender,RoutedEventArgs e)
    {
        DestinationPopup.IsOpen=false;
        ShowCollection();
    }

    void NewEntry(object sender,RoutedEventArgs e)=>OpenEditor(null);
    void EditEntry(object sender,RoutedEventArgs e)=>OpenEditor((SavedEntry)((Button)sender).DataContext);

    void OpenEditor(SavedEntry? item)
    {
        FillEntry(item);
        SavedList.Visibility=Visibility.Collapsed;
        EntryEditor.Visibility=Visibility.Visible;
        EntryName.Focus();
        EntryName.SelectAll();
    }
    void NameChanged(object sender,TextChangedEventArgs e)=>NameHint.Visibility=ShowIf(EntryName.Text.Length==0);

    void FillEntry(SavedEntry? item)
    {
        editingEntry=item;
        string kind=section switch { "Groups"=>"group", "Servers"=>"server", "Quick"=>"shortcut", _=>"workspace" };
        EditorHeading.Text=(item==null ? "New " : "Edit ")+kind;
        BackToList.Visibility=ShowIf(EntryRows.HasItems);
        CreateEntry.Content="+ New "+kind;
        NameHint.Text=section switch {
            "Groups"=>"Group name, e.g. Main accounts", "Servers"=>"Server name, e.g. Friends only",
            "Quick"=>"Shortcut name, e.g. Daily rewards", _=>"Workspace name, e.g. Evening setup"
        };
        EntryName.Text=item?.Name??"";
        Invite.Clear();
        InviteHint.Text=item==null ? "Paste a Roblox server share URL or game link with a private server code." :
            "Leave the link empty to keep the current invitation.";
        SaveEntryButton.Content=item==null ? "Save "+kind : section=="Workspaces" ? "Replace with current setup" : "Save changes";
        var selected=item?.Members.ToHashSet() ?? Rows.Items.Cast<AccountCard>().Select(c=>c.Account.Id).ToHashSet();
        MemberRows.Children.Clear();
        MemberScroll.ScrollToTop();
        foreach (var p in store.Items)
        {
            var check=new CheckBox { Content=p.Handle,Tag=p.Id,IsChecked=selected.Contains(p.Id),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Style=(Style)FindResource("memberOption"),Margin=new(0,2,4,2) };
            if (section=="Quick")
            {

                check.IsChecked=selected.Count==1 && selected.Contains(p.Id);
                check.Checked+=SelectOneProfile;
            }
            MemberRows.Children.Add(check);
        }
        if (section=="Quick") PrepareDestinations(item);
        string destinationName=selectedServer?.Name??(Place.Text.Trim().Length==0 ? "No game selected" : "Current game");
        WorkspaceHint.Text=$"{destinationName}  ·  {Overlay.Clients.Count} windows  ·  Include these accounts";
        ToolNote.Text=libraryError ? "Unable to read library.dpapi. Saving is disabled to protect existing data." : section switch
        {
            "Quick"=>"Choose a game and one account, or select a workspace. Saved shortcuts also appear in the tray.",
            "Groups"=>"Choose accounts for a folder. An account can belong to several groups.",
            "Servers"=>"Select an invite, then choose Play on a card. Roblox opens inside that profile. Links are encrypted locally.",
            _=>"Save accounts, game, window layout, resource settings and OCR rules. Restore won’t start games."
        };
    }

    bool Commit(SavedEntry[] updated)
    {
        if (libraryError) return false;
        try { LibraryFile.Save(store.Folder,updated); }
        catch (Exception) { ToolNote.Text="Could not save your library. Check folder permissions."; return false; }
        entries=updated;
        if (selectedServer!=null) SetServer(entries.FirstOrDefault(x=>x.Id==selectedServer.Id));
        RefreshEntries();
        FilterCards();
        return true;
    }

    internal void SaveEntry(object sender,RoutedEventArgs e)
    {
        string name=EntryName.Text.Trim();
        if (name.Length==0 || name.Contains("://")) { ToolNote.Text="Enter a short name, without a URL."; return; }
        if (entries.Any(x=>x.Kind==section && x.Id!=editingEntry?.Id && x.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))
        { ToolNote.Text="That name is already in use."; return; }
        var members=MemberRows.Children.Cast<CheckBox>().Where(c=>c.IsChecked==true).Select(c=>(Guid)c.Tag).ToArray();
        var quick=section=="Quick" ? destination : null;
        if (section=="Quick" && quick==null) { ToolNote.Text="Select a place, saved server or workspace first."; return; }
        if (quick?.Restore==true) members=[];
        else if (section!="Servers" && members.Length==0) { ToolNote.Text="Select a linked account."; return; }
        string? link=null;
        Workspace? setup=null;
        try
        {
            if (section=="Servers")
            {
                link=InviteLink.Normalize(Invite.Password.Length==0 ? editingEntry?.Link??"" : Invite.Password);
                members=[];
            }
            if (section=="Workspaces") setup=CaptureWorkspace();
        }
        catch (FormatException) { ToolNote.Text=section=="Servers" ? "Check the Roblox server invitation link." : "Select a valid game or a saved private server first."; return; }
        catch (InvalidOperationException ex) { ToolNote.Text=ex.Message; return; }
        var saved=new SavedEntry(editingEntry?.Id??Guid.NewGuid(),name,members,link,setup,quick);
        if (!Commit([saved,..entries.Where(x=>x.Id!=saved.Id)])) return;
        ShowCollection();
        ToolNote.Text=$"Saved {name}.";
    }

    void DeleteEntry(object sender,RoutedEventArgs e)
    {
        var item=(SavedEntry)((Button)sender).DataContext;
        if (entries.Any(x=>x.Quick?.EntryId==item.Id))
        { ToolNote.Text="Edit or delete the Quick Launch shortcut that uses this entry first."; return; }
        if (entries.Any(x=>x.Desk?.ServerId==item.Id))
        { ToolNote.Text="This server is used by a workspace. Replace or remove that workspace first."; return; }
        Dialog("Delete "+item.Name+"?","This removes the saved entry only. Linked accounts stay on this PC.","Delete",()=>{
            if (Commit(entries.Where(x=>x.Id!=item.Id).ToArray())) ShowCollection();
            return Task.FromResult(true);
        });
    }

    void SetServer(SavedEntry? server)
    {
        selectedServer=server;
        if (server!=null) Place.Clear();
        PlaceField.Visibility=ShowIf(server==null);
        ServerChip.Visibility=ShowIf(server!=null);
        ServerChip.Content=server==null ? "" : "×   "+server.Name;
    }
    void ClearServer(object sender,RoutedEventArgs e)=>SetServer(null);

    internal void AllAccounts(object sender,RoutedEventArgs e)
    {
        filterId=null;
        Search.Clear();
        CloseTools(sender,e);
    }

    internal void UseEntry(object sender,RoutedEventArgs e)
    {
        var item=(SavedEntry)((Button)sender).DataContext;
        if (item.Quick!=null) { RunShortcut(item); return; }
        ApplyEntry(item);
    }

    void ApplyEntry(SavedEntry item)
    {
        if (item.Desk!=null)
        {
            if (Overlay.Busy) { ToolNote.Text="Stop monitoring and close any overlay editors first."; return; }
            var server=entries.FirstOrDefault(x=>x.Id==item.Desk.ServerId);
            if (item.Desk.ServerId!=null && server?.Link==null) { ToolNote.Text="Saved server is unavailable."; return; }
            if (!store.Items.Any(p=>item.Members.Contains(p.Id))) { ToolNote.Text="Relink or select accounts for this workspace first."; return; }
            var d=item.Desk;
            Dialog("Restore "+item.Name+"?", $"{server?.Name??("Place "+d.Place)} · {item.Members.Length} accounts · {d.Slots.Length} window slots. Restores resources and replaces OCR selections on matching open windows in client order. Auto Trim will be {(d.Resources.Auto?"on":"off")}. Monitoring stays off.",
                "Restore",async ()=>{ await RestoreWorkspace(item,server); return true; });
            Confirm.IsDefault=false;
            return;
        }
        if (item.Link!=null) SetServer(item);
        else { filterId=item.Id; Search.Clear(); }
        CloseTools(this,new());
    }

    internal sealed record SearchHit(ulong RootPlaceId,string Name,string? CreatorName,long? PlayerCount,bool IsSponsored=false)
    {
        public string Details=>(string.IsNullOrWhiteSpace(CreatorName) ? "Unknown creator" : CreatorName)+
            (PlayerCount is null ? "" : $"   ·   {PlayerCount:N0} playing")+$"   ·   {RootPlaceId}";
    }

    internal static SearchHit[] ParseResults(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var results=new List<SearchHit>();
        var seen=new HashSet<ulong>();
        var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var group in doc.RootElement.GetProperty("searchResults").EnumerateArray())
        {
            if (!group.TryGetProperty("contentGroupType",out var type) || type.GetString()!="Game" ||
                !group.TryGetProperty("contents",out var games) || games.ValueKind!=JsonValueKind.Array) continue;
            foreach (var game in games.EnumerateArray())
            {
                if (game.ValueKind!=JsonValueKind.Object) continue;
                try
                {
                    if (game.Deserialize<SearchHit>(options) is {RootPlaceId:>0,IsSponsored:false} hit &&
                        !string.IsNullOrWhiteSpace(hit.Name) && seen.Add(hit.RootPlaceId)) results.Add(hit);
                }
                catch (JsonException) { }
                if (results.Count==30) break;
            }
            if (results.Count==30) break;
        }
        return results.ToArray();
    }

    internal static async Task<SearchHit[]> SearchCatalog(string query,CancellationToken token)
    {
        if (query.Length is 0 or >100 || query.Contains("://") || InviteLink.LooksPrivate(query)) throw new FormatException();
        string url=$"https://apis.roblox.com/search-api/omni-search?searchQuery={Uri.EscapeDataString(query)}&pageToken=&sessionId={Guid.NewGuid()}";
        return ParseResults(await catalog.GetStringAsync(url,token));
    }

    void SearchKey(object sender,KeyEventArgs e)
    {
        if (e.Key==Key.Enter) { e.Handled=true; FindGames(sender,e); }
    }
    void QueryChanged(object sender,TextChangedEventArgs e)
    {
        QueryHint.Visibility=ShowIf(Query.Text.Length==0);
        searchRequest?.Cancel();
        GameResults.ItemsSource=null;
    }

    internal async void FindGames(object sender,RoutedEventArgs e)
    {
        searchRequest?.Cancel();
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        searchRequest=request;
        GameResults.ItemsSource=null;
        ToolNote.Text="Searching Roblox…";
        try
        {
            var hits=await SearchCatalog(Query.Text.Trim(),request.Token);
            if (request.IsCancellationRequested) return;
            GameResults.ItemsSource=hits;
            ResultScroll.ScrollToTop();
            ToolNote.Text=hits.Length==0 ? "No results. Try another game name." : $"{hits.Length} results · Check the creator before playing.";
        }
        catch (Exception) when (request.IsCancellationRequested) { }
        catch (FormatException) { ToolNote.Text="Enter a game name without a URL."; }
        catch (Exception) { ToolNote.Text="Roblox search is unavailable. Try again or use a Place ID."; }
        finally { if (searchRequest==request) searchRequest=null; }
    }

    internal void SelectResult(object sender,RoutedEventArgs e)
    {
        var hit=(SearchHit)((Button)sender).DataContext;
        SetServer(null);
        Place.Text=hit.RootPlaceId.ToString();
        CloseTools(sender,e);
    }
    void PlayResult(object sender,RoutedEventArgs e)
    {
        SelectResult(sender,e);
        if (store.Items.Length==0) { HowTo(sender,e); return; }
        ChooseProfile(sender,e);
    }
    void StarResult(object sender,RoutedEventArgs e)
    {
        if (!LoadGames()) return;
        var hit=(SearchHit)((Button)sender).DataContext;
        if (games.Any(g=>g.Id==hit.RootPlaceId)) { ToolNote.Text="Already in your favorites."; return; }
        if (!SaveFavorites(games.Select(g=>g.Id).Prepend(hit.RootPlaceId))) { ToolNote.Text=GameFeedback.Text; return; }
        games.Insert(0,new(hit.RootPlaceId,hit.Name));
        GameList.Items.Refresh();
        ToolNote.Text="Added to favorites.";
    }
}
