using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace RobloxTools;

public partial class MainWindow
{
    internal string? favoriteRoot;
    readonly List<Favorite> games=[];
    bool loadedGames;
    string FavoritePath=>Path.Combine(favoriteRoot!,"favorites.txt");
    internal sealed record Favorite(ulong Id,string Name,BitmapImage? Cover=null);
    record Universe(long UniverseId);
    record GameInfo(string Name);
    record IconInfo(string State,string ImageUrl);
    record Results<T>(T[] Data);
    static readonly HttpClient catalog=new(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
        { Timeout=TimeSpan.FromSeconds(8), MaxResponseContentBufferSize=2_000_000 };
    static readonly SemaphoreSlim downloads=new(3);

    internal static async Task<Favorite> Lookup(ulong id,CancellationToken token)
    {
        var result=new Favorite(id,$"Place {id}");
        await downloads.WaitAsync(token);
        try
        {
            var game=await catalog.GetFromJsonAsync<Universe>($"https://apis.roblox.com/universes/v1/places/{id}/universe",token);
            if (game is not { UniverseId: >0 }) return result;
            var names=await catalog.GetFromJsonAsync<Results<GameInfo>>($"https://games.roblox.com/v1/games?universeIds={game.UniverseId}",token);
            if (names?.Data?.FirstOrDefault()?.Name is {Length:>0} name) result=result with {Name=name};
            var icons=await catalog.GetFromJsonAsync<Results<IconInfo>>($"https://thumbnails.roblox.com/v1/games/icons?universeIds={game.UniverseId}&size=256x256&format=Png&isCircular=false",token);
            if (icons?.Data?.FirstOrDefault() is not {State:"Completed"} icon ||
                !Uri.TryCreate(icon.ImageUrl,UriKind.Absolute,out var url) || url.Scheme!="https" ||
                !url.IsDefaultPort || !url.Host.EndsWith(".rbxcdn.com",StringComparison.OrdinalIgnoreCase)) return result;
            using var stream=new MemoryStream(await catalog.GetByteArrayAsync(url,token));
            var image=new BitmapImage();
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.StreamSource=stream;
            image.DecodePixelWidth=256;
            image.EndInit();
            image.Freeze();
            return result with {Cover=image};
        }
        catch (Exception) when (!token.IsCancellationRequested) { return result; }
        finally { downloads.Release(); }
    }

    readonly HashSet<ulong> fetching=[];
    async Task LoadCover(Favorite favorite)
    {
        if (!fetching.Add(favorite.Id)) return;
        try
        {
            var info=await Lookup(favorite.Id,lifetime.Token);
            int i=games.FindIndex(x=>x.Id==favorite.Id);
            if (i<0 || lifetime.IsCancellationRequested) return;
            games[i]=info;
            GameList.Items.Refresh();
            if (ToolsPanel.Visibility==Visibility.Visible && section=="Quick" && destination?.Place==info.Id)
                SetDestination(new("Favorite · "+info.Name, destination));
        }
        catch (OperationCanceledException) { }
        finally { fetching.Remove(favorite.Id); }
    }

    bool LoadGames()
    {
        if (!loadedGames)
        {
            try
            {
                var ids=File.Exists(FavoritePath) ? File.ReadAllLines(FavoritePath).Select(PlayerLauncher.ParsePlace).Where(id=>id>0).Distinct().ToArray() : [];
                games.AddRange(ids.Select(id=>new Favorite(id,$"Place {id}")));
                GameList.ItemsSource=games;
                loadedGames=true;
            }
            catch (Exception) { Dialog("Favorites unavailable","Check favorites.txt in the RobloxTools data folder."); return false; }
        }
        return true;
    }

    internal void FavoritesClick(object sender,RoutedEventArgs e)
    {
        if (!LoadGames()) return;
        GameInput.Text=InviteLink.LooksPrivate(Place.Text) ? "" : Place.Text;
        GameFeedback.Text="Enter a game link or Place ID. Click a cover to select a game or Play to choose an account.";
        Library.Visibility=Visibility.Collapsed;
        FavoritesPanel.Visibility=Visibility.Visible;
        foreach (var item in games.Where(g=>g.Cover==null).ToArray()) _=LoadCover(item);
    }

    void HideFavorites(object sender,RoutedEventArgs e)
    {
        FavoritesPanel.Visibility=Visibility.Collapsed;
        Library.Visibility=ShowIf(store.Items.Length>0);
        GameInput.Clear();
    }

    bool SaveFavorites(IEnumerable<ulong> ids)
    {
        try
        {
            Directory.CreateDirectory(favoriteRoot!);
            File.WriteAllLines(FavoritePath+".new",ids.Select(id=>id.ToString()));
            File.Move(FavoritePath+".new",FavoritePath,true);
            return true;
        }
        catch (Exception) { GameFeedback.Text="Could not save favorites. Check folder permissions."; return false; }
    }

    internal void AddGame(object sender,RoutedEventArgs e)
    {
        ulong id;
        if (InviteLink.LooksPrivate(GameInput.Text)) { GameFeedback.Text="Save invitations under Private servers."; return; }
        try { id=PlayerLauncher.ParsePlace(GameInput.Text); }
        catch (FormatException) { id=0; }
        if (id==0) { GameFeedback.Text="Enter a numeric Place ID or a Roblox game link."; return; }
        if (games.Any(g=>g.Id==id)) { GameFeedback.Text="Already in your favorites."; return; }
        if (!SaveFavorites(games.Select(g=>g.Id).Prepend(id))) return;
        games.Insert(0,new(id,$"Place {id}"));
        GameList.Items.Refresh();
        GameInput.Clear();
        GameFeedback.Text="Saved. Click the cover to select this place or Play to choose an account.";
        _=LoadCover(games[0]);
    }

    internal void ForgetGame(object sender,RoutedEventArgs e)
    {
        ulong id=(ulong)((Button)sender).Tag;
        if (!SaveFavorites(games.Where(g=>g.Id!=id).Select(g=>g.Id))) return;
        games.RemoveAll(g=>g.Id==id);
        GameList.Items.Refresh();
        GameFeedback.Text="Favorite removed.";
    }

    void SelectGame(object sender,RoutedEventArgs e)
    {
        ClearServer(sender,e);
        Place.Text=((Button)sender).Tag.ToString();
        HideFavorites(sender,e);
    }
    internal void PlayGame(object sender,RoutedEventArgs e)
    {
        SelectGame(sender,e);
        ChooseProfile(sender,e);
    }
}
