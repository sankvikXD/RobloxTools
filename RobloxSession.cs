using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace RobloxTools;

// Only the embedded browser manages authentication. The two requests are scoped
// to one profile and their own Roblox endpoints.
internal sealed class RobloxSession(CoreWebView2Environment environment, Guid id)
{
    const string Identity = "https://users.roblox.com/v1/users/authenticated";
    const string Presence = "https://presence.roblox.com/v1/presence/users";
#if DEBUG
    internal Action<CoreWebView2>? ConfigureTest;
#endif
    internal static string ProfileName(Guid id) => "user_" + id.ToString("N");

    internal static Task<CoreWebView2Environment> EnvironmentAsync(string? folder = null) =>
        CoreWebView2Environment.CreateAsync(null, folder ?? Path.Combine(ProfileStore.Root, "WebView2"),
            new CoreWebView2EnvironmentOptions { Language = "en-US" });

    public Task<(int, JsonElement)> GetIdentity(CancellationToken token) => Request(Identity, null, token);

    internal async Task<bool?> CheckSignIn(Profile profile, CancellationToken token)
    {
        if (profile.Id != id || profile.UserId <= 0) return false;
        var (status, user) = await GetIdentity(token);
        if (status == 401) return false;
        if (status != 200 || user.ValueKind != JsonValueKind.Object ||
            !user.TryGetProperty("id", out var key) || key.ValueKind != JsonValueKind.Number ||
            !key.TryGetInt64(out long actual) || actual <= 0) return null;
        return actual == profile.UserId;
    }

    internal async Task<bool> Matches(Profile profile, CancellationToken token) =>
        await CheckSignIn(profile, token) ?? throw new IOException("Account verification unavailable.");

    public async Task<PresenceState> GetPresence(long userId, CancellationToken token)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new { userIds = new[] { userId } });
        var (status, json) = await Request(Presence, body, token);
        if (status == 200 && json.ValueKind == JsonValueKind.Object &&
            json.TryGetProperty("userPresences", out var users) && users.ValueKind == JsonValueKind.Array)
        {
            foreach (var user in users.EnumerateArray())
                if (user.TryGetProperty("userId", out var key) && key.TryGetInt64(out long returnedId) &&
                    returnedId == userId && user.TryGetProperty("userPresenceType", out var type) &&
                    type.TryGetInt32(out int value) && value is >= 0 and <= 4)
                    return (PresenceState)value;
        }
        return PresenceState.Unknown;
    }

    async Task<(int, JsonElement)> Request(string endpoint, byte[]? body, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = ProfileName(id);
        const int HwndMessage = -3;
        var controller = await environment.CreateCoreWebView2ControllerAsync(HwndMessage, options);
        try
        {
            token.ThrowIfCancellationRequested();
            var view = controller.CoreWebView2;
            var result = new TaskCompletionSource<(int, JsonElement)>(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Settings.IsScriptEnabled = false;
            view.Settings.IsWebMessageEnabled = false;
            view.Settings.AreHostObjectsAllowed = false;
            view.NavigationStarting += (_, e) => { if (e.Uri != endpoint) e.Cancel = true; };
            view.NavigationCompleted += (_, e) => {
                if (!e.IsSuccess && e.HttpStatusCode == 0) result.TrySetException(new IOException("Roblox request failed."));
            };
            view.WebResourceResponseReceived += async (_, e) =>
            {
                try
                {
                    if (e.Request.Uri != endpoint || result.Task.IsCompleted) return;
                    int status = e.Response.StatusCode;
                    if (status != 200) { result.TrySetResult((status, default)); return; }
                    using var stream = await e.Response.GetContentAsync();
                    if (stream == null) { result.TrySetResult((status, default)); return; }
                    // WebView2's COM stream only supports reads at buffer offset zero.
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, 4096, token);
                    result.TrySetResult((status, JsonSerializer.Deserialize<JsonElement>(buffer.ToArray())));
                }
                catch (Exception ex) { result.TrySetException(ex); }
            };
#if DEBUG
            ConfigureTest?.Invoke(view);
#endif
            using var content = body == null ? null : new MemoryStream(body);
            var headers = "Cache-Control: no-cache\r\nAccept: application/json";
            if (content != null) headers += "\r\nContent-Type: application/json";
            var request = environment.CreateWebResourceRequest(endpoint, content == null ? "GET" : "POST", content, headers);
            view.NavigateWithWebResourceRequest(request);
            return await result.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
        }
        finally { controller.Close(); }
    }
}
