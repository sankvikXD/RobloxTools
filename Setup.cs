using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Windows.Media.Ocr;

namespace RobloxTools;

internal record SetupRow(string Name, bool Ok, string Status, string Action, string Link)
{
    internal static SetupRow[] Inspect()
    {
        SetupRow Probe(string name,string action,string link,Func<(bool,string)> check)
        {
            try
            {
                var (ok,status)=check();
                return new(name,ok,status,action,link);
            }
            catch (Exception) { return new(name,false,"Check unavailable",action,link); }
        }
        return [
            Probe("Roblox Player","Get Player","https://www.roblox.com/download",() => {
                bool found=false;
                foreach (var file in PlayerLauncher.Candidates(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
                {
                    found=true;
                    if (!PlayerLauncher.VerifyPlayer(file)) continue;
                    var v=FileVersionInfo.GetVersionInfo(file);
                    return (true,$"Verified · {v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}");
                }
                return (false,found ? "Signature check failed" : "Not found");
            }),
            Probe("WebView2","Get runtime","https://developer.microsoft.com/microsoft-edge/webview2/",() => {
                try
                {
                    var value=CoreWebView2Environment.GetAvailableBrowserVersionString();
                    if (Version.TryParse(value.Split(' ')[0],out var version)) return (true,"Available · "+version);
                }
                catch (WebView2RuntimeNotFoundException) { }
                return (false,"Runtime not found");
            }),
            Probe("Windows OCR","Languages","ms-settings:regionlanguage",() => {
                var tags=OcrEngine.AvailableRecognizerLanguages.Where(l=>OcrEngine.TryCreateFromLanguage(l)!=null)
                    .Select(l=>l.LanguageTag).Order().ToArray();
                return tags.Length>0 ? (true,string.Join(", ",tags)) : (false,"No usable OCR languages");
            })
        ];
    }

    internal static string Describe(IEnumerable<SetupRow> rows)=>
        $"RobloxTools v{Releases.Installed} ({(InstallerAsset.InstalledByMsi ? "MSI" : "portable")})\r\n"+
        $"Windows {Environment.OSVersion.Version} · x64\r\n"+
        string.Join("\r\n",rows.Select(r=>$"{r.Name} · {r.Status}"));
}

public partial class MainWindow
{
    void ResizeNews()=>NewsScroll.Height=Math.Clamp(ActualHeight-208,240,560);

    int FillNews()
    {
        NewsItems.Children.Clear();
        using var reader=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("RobloxTools.Changelog")!);
        int count=0;
        bool active=false;
        while (reader.ReadLine() is string line)
        {
            if (line.StartsWith("## "))
            {
                if (active) break;
                active=line.Trim()=="## "+Releases.Installed;
                continue;
            }
            if (!active) continue;
            if (line.StartsWith("### "))
            {
                var heading=new TextBlock { Text=line[4..],FontSize=16,FontWeight=FontWeights.SemiBold,
                    Margin=new Thickness(0,count==0 ? 0 : 14,0,10) };
                heading.SetResourceReference(TextBlock.ForegroundProperty,"accent");
                NewsItems.Children.Add(heading);
            }
            else if (line.StartsWith("- "))
            {
                var row=new TextBlock { TextWrapping=TextWrapping.Wrap,LineHeight=20,Margin=new Thickness(0,0,0,9) };
                var parts=line[2..].Replace("`","").Split("**");
                for (int i=0;i<parts.Length;i++)
                    row.Inlines.Add(new System.Windows.Documents.Run(parts[i]) {
                        FontWeight=i%2==1 ? FontWeights.Bold : FontWeights.Normal });
                NewsItems.Children.Add(row);
                count++;
            }
        }
        return count;
    }

    internal void ShowNews(bool firstRun)
    {
        var marker=Path.Combine(store.Folder,"news-"+Releases.Installed);
        if (Modal.Visibility==Visibility.Visible || (firstRun && File.Exists(marker))) return;
        int count=FillNews();
        Dialog($"What's new in v{Releases.Installed}",$"Full changelog  ·  {count} changes","Got it");
        DialogCard.Width=650;
        ResizeNews();
        NewsScroll.Visibility=NewsLinks.Visibility=Visibility.Visible;
        NewsScroll.ScrollToTop();
        NewsScroll.Focus();
        if (!firstRun) return;
        try { Directory.CreateDirectory(store.Folder); File.WriteAllText(marker,"seen"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    void NewsLink(object sender,RoutedEventArgs e)
    {
        Cancel(sender,e);
        PageClick(AccountsTab,new());
        if (FavoritesPanel.Visibility==Visibility.Visible) HideFavorites(this,new());
        OpenTools(sender,e);
    }
}

public partial class SessionPage
{
    internal Action? ShowNews;
    internal Action<Version,Action>? ConfirmInstall;
    internal string Diagnostics {get;private set;}="";
    void OpenNews(object sender,RoutedEventArgs e)=>ShowNews?.Invoke();

    async void OpenSetup(object sender,RoutedEventArgs e)=>await CheckSetup();

    internal async Task CheckSetup()
    {
        Summary.Visibility=Visibility.Collapsed;
        SetupPanel.Visibility=Visibility.Visible;
        if (!RecheckButton.IsEnabled) return;
        CopyButton.IsEnabled=RecheckButton.IsEnabled=false;
        SetupNote.Text="Checking local components…";
        try
        {
            var rows=await Task.Run(SetupRow.Inspect);
            if (lifetime.IsCancellationRequested) return;
            Diagnostics=SetupRow.Describe(rows);
            SetupRows.ItemsSource=rows;
            SetupNote.Text=rows.All(r=>r.Ok) ? "All three components are available. Diagnostics contain only versions, status and languages." :
                "Check the highlighted components, then select Recheck. Diagnostics stay local.";
            CopyButton.IsEnabled=true;
        }
        catch (Exception) { SetupNote.Text="Could not check this installation. Try again."; }
        finally { RecheckButton.IsEnabled=true; }
    }

    void CopyDiagnostics(object sender,RoutedEventArgs e)
    {
        try { Clipboard.SetText(Diagnostics); SetupNote.Text="Diagnostics copied. No accounts, paths, game data or webhooks included."; }
        catch (System.Runtime.InteropServices.ExternalException) { SetupNote.Text="Clipboard busy. Try again."; }
    }

    void OpenFix(object sender,RoutedEventArgs e)
    {
        if (sender is not Button {DataContext:SetupRow row}) return;
        try { Process.Start(new ProcessStartInfo(row.Link) { UseShellExecute=true }); }
        catch (Exception) { SetupNote.Text="Open manually · "+row.Link; }
    }
}
