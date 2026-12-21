using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace RobloxTools;

internal sealed class TextWatch
{
    public string Phrase { get; }
    bool notified;
    int misses;

    readonly long cooldownMs;
    long nextAlert;
    public TextWatch(string phrase,int cooldownSeconds=0)
    {
        cooldownMs=1000L*cooldownSeconds;
        Phrase = Normalize(phrase);
        if (Phrase.Length is 0 or > 256) throw new ArgumentException("Enter a phrase of up to 256 characters.");
    }

    static string Normalize(string value) => Regex.Replace(value.Trim(), @"\s+", " ");

    public bool Matches(string text) =>
        Normalize(text).Contains(Phrase, StringComparison.OrdinalIgnoreCase);

    // Report brief matches immediately. One missed reading can be OCR noise.
    public bool ShouldAlert(string text,long? now=null)
    {
        if (Matches(text))
        {
            misses = 0;
            // An appearance inside the cooldown stays suppressed until it disappears.
            if ((now ?? Environment.TickCount64)<nextAlert) notified=true;
            return !notified;
        }
        if (notified && ++misses >= 2) notified = false;
        return false;
    }

    public void Pause() => misses = 0;
    public void Delivered(long? now=null)
    {
        notified=true;
        nextAlert=(now ?? Environment.TickCount64)+cooldownMs;
    }
    public void Retry() { notified=false; nextAlert=0; }
}

internal sealed class DiscordPing
{
    public string Id { get; }
    public bool IsRole { get; }
    public string Mention => IsRole ? $"<@&{Id}>" : $"<@{Id}>";

    DiscordPing(string id, bool role) => (Id, IsRole) = (id, role);

    public static bool TryParse(string input, out DiscordPing? ping)
    {
        ping = null;
        var value = input.Trim();
        if (value.Length == 0) return true;
        var match = Regex.Match(value,
            @"\A(?:(?<id>[1-9][0-9]{14,19})|<@(?:!|(?<role>&))?(?<id>[1-9][0-9]{14,19})>|(?<role>role:)\s*(?<id>[1-9][0-9]{14,19}))\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        string id = match.Groups["id"].Value;
        if (!match.Success || !ulong.TryParse(id, out _)) return false;
        ping = new DiscordPing(id, match.Groups["role"].Success);
        return true;
    }
}

internal sealed record DiscordTarget(Uri Hook, DiscordPing? Ping);

internal sealed class Discord(HttpClient client)
{
    readonly SemaphoreSlim sender = new(1,1);
    long nextSend;

    // One in-flight post for the shared hook. Clients keep their own OCR history.
    internal async Task<bool> SendForClient(DiscordTarget target, string content, Func<bool> canSend, CancellationToken token, byte[]? image=null,string fileName="match.jpg")
    {
        await sender.WaitAsync(token);
        try
        {
            long delay = nextSend - Environment.TickCount64;
            if (delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), token);
            token.ThrowIfCancellationRequested();
            if (!canSend()) return false;
            var wait = await Send(target, content, token, image,fileName);
            nextSend = Environment.TickCount64 + (long)Math.Max(500, wait.TotalMilliseconds);
            return wait == TimeSpan.Zero;
        }
        finally { sender.Release(); }
    }
    public static readonly Discord Live = new(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(10) });

    public static Uri? Parse(string address)
    {
        var match = Regex.Match(address.Trim(),
            @"\Ahttps://(?:discord\.com|discordapp\.com)/api(?:/v\d+)?/webhooks/([0-9]{15,22})/([a-zA-Z0-9._-]{30,180})\z");
        return match.Success ? new Uri($"https://discord.com/api/webhooks/{match.Groups[1].Value}/{match.Groups[2].Value}?wait=true") : null;
    }

    public async Task<TimeSpan> Send(DiscordTarget target, string text, CancellationToken token, byte[]? image=null,string fileName="match.jpg")
    {
        // Never allow the watched phrase itself to select additional recipients.
        var ping = target.Ping;
        var body = new
        {
            content = ping == null ? text : $"{ping.Mention} {text}",
            allowed_mentions = new
            {
                parse = Array.Empty<string>(),
                users = ping is { IsRole: false } ? new[] { ping.Id } : Array.Empty<string>(),
                roles = ping is { IsRole: true } ? new[] { ping.Id } : Array.Empty<string>()
            },
            flags = 4
        };
        using HttpContent payload = image==null ? JsonContent.Create(body) : WithScreenshot();
        MultipartFormDataContent WithScreenshot()
        {
            var form=new MultipartFormDataContent();
            form.Add(JsonContent.Create(body),"payload_json");
            var photo=new ByteArrayContent(image);
            photo.Headers.ContentType=new("image/jpeg");
            form.Add(photo,"files[0]",fileName);
            return form;
        }
        using var response = await client.PostAsync(target.Hook, payload, token);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5);
            return wait.TotalSeconds < 2 ? TimeSpan.FromSeconds(2) : wait;
        }
        response.EnsureSuccessStatusCode();
        return TimeSpan.Zero;
    }
}
