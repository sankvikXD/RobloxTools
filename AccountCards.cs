using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobloxTools;

internal enum PresenceState { Unknown = -1, Offline, Online, InGame, InStudio, Invisible, Checking }

internal sealed class AccountCard(Profile account) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public Profile Account { get; private set; } = account;
    public ImageSource? Avatar { get; private set; }
    public string Initial => Account.Nick[..1].ToUpperInvariant();
    public string Alias => Account.Label == Account.Name ? "" : Account.Label;
    public PresenceState Presence { get; private set; } = account.UserId > 0 ? PresenceState.Checking : PresenceState.Unknown;
    public bool NeedsSignIn { get; private set; }
    public string Status => NeedsSignIn ? "Sign-in" : Presence switch
    {
        PresenceState.InGame => "In game",
        PresenceState.InStudio => "In Studio",
        PresenceState.Checking => "Checking…",
        _ => Presence.ToString()
    };
    public string Indicator => NeedsSignIn ? "#FFBB83" : Presence switch
    {
        PresenceState.Online => "#87D9B6",
        PresenceState.InGame => "#80B8FF",
        PresenceState.InStudio => "#BCABF6",
        PresenceState.Offline => "#969BA5",
        _ => "#707580"
    };

    public void RequireSignIn(bool required)
    {
        if (NeedsSignIn == required) return;
        NeedsSignIn = required;
        PropertyChanged?.Invoke(this, new(null));
    }

    public void SetProfile(Profile profile)
    {
        if (profile == Account) return;
        Account = profile;
        PropertyChanged?.Invoke(this, new(null));
    }
    public void SetStatus(PresenceState state)
    {
        if (state == Presence) return;
        Presence = state;
        PropertyChanged?.Invoke(this, new(nameof(Status)));
        PropertyChanged?.Invoke(this, new(nameof(Indicator)));
    }
    public void SetAvatar(ImageSource avatar)
    {
        Avatar = avatar;
        PropertyChanged?.Invoke(this, new(nameof(Avatar)));
    }
}

internal sealed class PublicProfiles(HttpClient http)
{
    internal static readonly PublicProfiles Live = new(new HttpClient(new HttpClientHandler
    {
        UseCookies = false, AllowAutoRedirect = false, MaxConnectionsPerServer = 4
    }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 2_000_000 });

    internal record User(long Id, string Name, string DisplayName);
    record Headshot(long TargetId, string State, string? ImageUrl);
    record Batch<T>(T[] Data);

    internal async Task<User[]> Names(long[] ids, CancellationToken token)
    {
        using var response = await http.PostAsJsonAsync("https://users.roblox.com/v1/users", new { userIds = ids }, token);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<Batch<User>>(token);
        return result?.Data?.Where(x => x != null && ids.Contains(x.Id) && ProfileStore.ValidNick(x.Name) &&
            !string.IsNullOrWhiteSpace(x.DisplayName)).ToArray() ?? [];
    }

    internal async Task Avatars(AccountCard[] cards, CancellationToken token)
    {
        var ids = string.Join(",", cards.Select(c => c.Account.UserId));
        string url = $"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={ids}&size=150x150&format=Png&isCircular=false";
        var shots = await http.GetFromJsonAsync<Batch<Headshot>>(url, token);
        foreach (var shot in shots?.Data ?? [])
        {
            if (shot?.State != "Completed" || !Uri.TryCreate(shot.ImageUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" || !uri.IsDefaultPort || !uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase))
                continue;
            var card = cards.FirstOrDefault(c => c.Account.UserId == shot.TargetId);
            if (card == null) continue;
            try
            {
                var bytes = await http.GetByteArrayAsync(uri, token);
                using var buffer = new MemoryStream(bytes);
                var image = new BitmapImage();
                image.BeginInit();
                image.StreamSource = buffer;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 150;
                image.EndInit();
                image.Freeze();
                card.SetAvatar(image);
            }
            catch (Exception) when (!token.IsCancellationRequested) { /* Keep the last avatar or initial. */ }
        }
    }
}

// Fill the available width with square cards. Bound their size on wide screens.
public sealed class CardPanel : Panel
{
    const double Gap = 14;
    int columns;
    double side;

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 244 : available.Width;
        columns = Math.Max(1, (int)((width + Gap) / (202 + Gap)));
        side = Math.Min(254, Math.Floor((width + Gap) / columns - Gap));
        foreach (UIElement child in InternalChildren) child.Measure(new Size(side, side));
        var lines = (InternalChildren.Count + columns - 1) / columns;
        return new Size(width, Math.Max(0, lines * (side + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size size)
    {
        double step = columns == 1 ? 0 : Math.Min(side + 22, (size.Width - side) / (columns - 1));
        for (int i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i % columns * step, i / columns * (side + Gap), side, side));
        return size;
    }
}
