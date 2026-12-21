using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace RobloxTools;

internal record ReleaseInfo(Version Version, InstallerAsset? Installer)
{
    internal static ReleaseInfo Read(string json)
    {
        var version=Releases.Parse(json);
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        string name=$"RobloxTools-{version}-win-x64.msi";
        if (root.GetProperty("tag_name").GetString()=="v"+version &&
            root.TryGetProperty("assets",out var assets))
        {
            foreach (var item in assets.EnumerateArray())
            {
                if (item.GetProperty("name").GetString()!=name ||
                    !item.TryGetProperty("digest",out var hash) ||
                    hash.GetString() is not {Length:71} text || !text.StartsWith("sha256:",StringComparison.Ordinal) ||
                    !text[7..].All(Uri.IsHexDigit) || !item.GetProperty("size").TryGetInt64(out long size) ||
                    size is <=0 or > 268435456) continue;
                return new(version,new(version,size,text[7..]));
            }
        }
        return new(version,null);
    }
}

internal record InstallerAsset(Version Version,long Size,string Sha256)
{
    internal static bool InstalledByMsi
    {
        get
        {
            var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            try
            {
                using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\RobloxTools\Setup");
                var folder=key?.GetValue("InstallDir") as string ?? Path.Combine(local,"RobloxTools.App");
                return key?.GetValue("Shortcuts") is 1 && Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)
                    .Equals(Path.TrimEndingDirectorySeparator(folder),StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }
    }

    string Name=>$"RobloxTools-{Version}-win-x64.msi";
    string PathIn(string root)=>Path.Combine(root,"Updates",Name);
    internal bool Matches(Stream file)=>file.Length==Size &&
        Convert.ToHexString(SHA256.HashData(file)).Equals(Sha256,StringComparison.OrdinalIgnoreCase);

    internal static bool Trusted(Uri url)=>url.Scheme=="https" && url.IsDefaultPort && url.UserInfo=="" &&
        url.Host is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";

    internal async Task Stage(string root,CancellationToken token)
    {
        var path=PathIn(root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            using var cached=File.OpenRead(path);
            if (Matches(cached)) return;
        }
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        token=timeout.Token;
        using var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false });
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RobloxTools/"+Releases.Installed);
        var uri=new Uri($"https://github.com/sankvikXD/RobloxTools/releases/download/v{Version}/{Name}");
        for (int i=0;i<4 && Trusted(uri);i++)
        {
            using var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is Uri next)
            {
                uri=new Uri(uri,next);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length!=Size) throw new InvalidDataException();
            var temp=path+"."+Guid.NewGuid().ToString("N")+".part";
            try
            {
                using var input=await response.Content.ReadAsStreamAsync(token);
                using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,81920,true))
                {
                    var buffer=new byte[81920];
                    int count;
                    while ((count=await input.ReadAsync(buffer,token))!=0)
                    {
                        if (file.Position+count>Size) throw new InvalidDataException();
                        await file.WriteAsync(buffer.AsMemory(0,count),token);
                    }
                    file.Position=0;
                    if (!Matches(file)) throw new InvalidDataException();
                }
                token.ThrowIfCancellationRequested();
                File.Move(temp,path,true);
                return;
            }
            finally { File.Delete(temp); }
        }
        throw new InvalidDataException();
    }

    internal void Install(string root)
    {
        var path=PathIn(root);
        using var file=File.OpenRead(path);
        if (Version<=Releases.Installed || !InstalledByMsi || !Matches(file)) throw new InvalidDataException();
        using var installer=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe")) {
            UseShellExecute=false,ArgumentList={"/i",path,"/passive","/norestart"}
        });
    }
}
