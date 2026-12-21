using System.Runtime.InteropServices;
using System.Windows;

namespace RobloxTools;

internal record ResourcePreset(int Mode,bool Eco,int Gate,int Trigger,int Seconds,int Limit,bool Auto,bool Earnings);
internal record PlayerSlot(PlayerLayout.Box Bounds,bool Maximized,WatchRegion[] Areas);
internal record Workspace(ulong Place,Guid? ServerId,ResourcePreset Resources,WatchRule[] Rules,
    string Ping,PlayerSlot[] Slots);

public partial class ResourcePage
{
    internal ResourcePreset SnapshotSettings()=>new(profile,Eco.IsChecked==true,Trims.PressurePercent,
        thresholdMB,Trims.Cooldown,limit,Auto.IsChecked==true,mini?.EarningsSwitch.IsChecked??ShowEarnings);

    internal void ApplySettings(ResourcePreset preset)
    {
        Auto.IsChecked=false;
        profile=preset.Mode;
        saving=false;
        streak=0;
        Eco.IsChecked=preset.Eco;
        Trims.PressurePercent=preset.Gate;
        TriggerMB.Text=preset.Trigger.ToString();
        Interval.Text=preset.Seconds.ToString();
        Budget.Text=preset.Limit==0 ? "" : preset.Limit.ToString();
        ShowEarnings=preset.Earnings;
        if (mini!=null) mini.EarningsSwitch.IsChecked=ShowEarnings;
        Auto.IsChecked=preset.Auto && Auto.IsEnabled;
        UpdateProfile();
        RefreshView();
    }
}

internal static partial class PlayerLayout
{
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out Box box);
    [DllImport("user32.dll")] static extern nint MonitorFromRect(ref Box rect,uint flags);

    internal static PlayerSlot Snapshot(GameWindow game,WatchRegion[] areas)
    {
        if (!game.Exists || game.Minimized || !GetWindowRect(game.Handle,out var box))
            throw new InvalidOperationException("Restore minimized Player windows before saving their layout.");
        return new(box,IsZoomed(game.Handle),areas);
    }

    internal static async Task<bool> Position(GameWindow game,PlayerSlot slot,CancellationToken token)
    {
        if (!game.Exists || game.Minimized) return false;
        var b=slot.Bounds;
        var info=new MonitorInfo { Size=Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromRect(ref b,2),ref info)) return false;
        int w=b.Right-b.Left,h=b.Bottom-b.Top;
        if (w<=0 || h<=0) return false;
        if (b.Right<info.Work.Left+64 || b.Left>info.Work.Right-64 || b.Top>info.Work.Bottom-40 || b.Top<info.Work.Top-40)
            b=new(info.Work.Left,info.Work.Top,info.Work.Left+w,info.Work.Top+h);
        if (IsZoomed(game.Handle))
        {
            if (slot.Maximized && MonitorFromWindow(game.Handle,2)==MonitorFromRect(ref b,2)) return true;
            ShowWindowAsync(game.Handle,9);
            await Task.Delay(150,token);
        }
        if (!game.Exists || !SetWindowPos(game.Handle,0,b.Left,b.Top,w,h,4|16|0x4000)) return false;
        if (slot.Maximized) ShowWindowAsync(game.Handle,3);
        for (int attempt=0;attempt<10;attempt++)
        {
            await Task.Delay(100,token);
            if (!game.Exists || game.Minimized) return false;
            if (slot.Maximized ? IsZoomed(game.Handle) : GetWindowRect(game.Handle,out var current) && current==b) return true;
        }
        return false;
    }
}

public partial class OverlayPage
{
    internal WatchRule[] CurrentRules()
    {
        if (!DiscordPing.TryParse(Ping.Text,out _)) throw new FormatException();
        return previewWatch==null ? [] : WatchRule.Validate([new(previewWatch.Phrase,firstMessage,Ping.Text,firstCooldown),..extras]);
    }

    internal PlayerSlot[] SnapshotSlots()=>clients.Select(c=>PlayerLayout.Snapshot(c.Window,
        c.Regions.Select(r=>new WatchRegion(c.Width,c.Height,r.Area.X,r.Area.Y,r.Area.Width,r.Area.Height,
            languages[c.LanguageIndex].LanguageTag,r.Numeric,r.Tracker?.Rule)).ToArray())).ToArray();

    internal async Task<int> RestoreSlots(Workspace desk,bool layoutOnly=false)
    {
        if (!layoutOnly)
        {
            SetRules(desk.Rules);
            Ping.Text=desk.Ping;
        }
        var targets=clients.ToArray();
        int restored=0;
        picking=true;
        Update();
        try
        {
            for (int i=0;i<Math.Min(targets.Length,desk.Slots.Length);i++)
            {
                var client=targets[i];
                var slot=desk.Slots[i];
                if (!clients.Contains(client) || client.Window.Minimized) continue;
                if (!layoutOnly) client.Detach();
                if (!await PlayerLayout.Position(client.Window,slot,lifetime.Token)) continue;
                if (!layoutOnly && slot.Areas.Length!=0)
                {
                    int lang=Array.FindIndex(languages,l=>l.LanguageTag==slot.Areas[0].Language);
                    if (lang<0) continue;
                    try { await ReadRegions(client,slot.Areas[0],slot.Areas[1..],lang); }
                    catch (Exception) when (!closed) { continue; }
                }
                restored++;
            }
        }
        finally { picking=false; UpdatePreviewStorage(); Update(); }
        if (!layoutOnly) Note($"Workspace · {restored}/{desk.Slots.Length} windows restored. Review regions, messages and pings before starting.");
        return restored;
    }
}

public partial class MainWindow
{
    internal Workspace CaptureWorkspace()
    {
        if (selectedServer==null && InviteLink.LooksPrivate(Place.Text)) throw new FormatException();
        var id=selectedServer==null ? PlayerLauncher.ParsePlace(Place.Text) : 0;
        if (selectedServer==null && id==0) throw new FormatException();
        WatchRule[] rules;
        try { rules=Overlay.CurrentRules(); }
        catch (FormatException) { throw new InvalidOperationException("Check the current Overlay rules and ping."); }
        return new(id,selectedServer?.Id,MonitorPage.SnapshotSettings(),rules,Overlay.Ping.Text,Overlay.SnapshotSlots());
    }

    internal async Task RestoreWorkspace(SavedEntry entry,SavedEntry? server)
    {
        if (Overlay.Busy) { ToolNote.Text="Close overlay editors and stop monitoring first."; return; }
        var desk=entry.Desk!;
        filterId=entry.Id;
        Search.Clear();
        SetServer(server);
        if (server==null) Place.Text=desk.Place.ToString();
        Session.AutoGrid.IsChecked=false;
        MonitorPage.ApplySettings(desk.Resources);
        DialogTitle.Text="Restoring "+entry.Name;
        DialogText.Text="Positioning open windows and checking saved regions…";
        int restored=await Overlay.RestoreSlots(desk);
        CloseTools(this,new());
        GameLabel.Text=restored==desk.Slots.Length ? "Workspace restored" : $"Restored {restored}/{desk.Slots.Length} windows · reapply after launch";
        showLaunchResultUntil=DateTime.UtcNow.AddSeconds(12);
    }
}
