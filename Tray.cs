using System.Windows;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace RobloxTools;

public partial class MainWindow
{
    Forms.NotifyIcon? tray;
    Drawing.Icon? trayIcon;
    WindowState restoreState;
    internal void ConnectTray()
    {
        Forms.WindowsFormsSynchronizationContext.AutoInstall=false;
        try
        {
            trayIcon=Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ??
                (Drawing.Icon)Drawing.SystemIcons.Application.Clone();
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("Show RobloxTools",null,(_,_)=>RestoreTray());
            var quick = new Forms.ToolStripMenuItem("Quick Launch");
            menu.Items.Add(quick);
            var layouts=new Forms.ToolStripMenuItem("Quick layout");
            menu.Items.Add(layouts);
            var quiet=new Forms.ToolStripMenuItem("Quiet mode");
            menu.Items.Add(quiet);
            quiet.Click+=(_,_)=>{
                Session.Quiet.IsChecked=Session.Quiet.IsChecked!=true;
                Session.ToggleQuiet(this,new());
            };
            menu.Opening += (_, _) => {
                PopulateShortcuts(quick);
                PopulateLayouts(layouts);
                quiet.Checked=Session.Quiet.IsChecked==true;
            };
            menu.Items.Add("Stop monitoring (F8)",null,(_,_)=>Overlay.Stop());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit",null,(_,_)=>Close());
            tray=new Forms.NotifyIcon {
                Icon=trayIcon,Text="RobloxTools",ContextMenuStrip=menu,Visible=true
            };
            tray.DoubleClick+=(_,_)=>RestoreTray();
            tray.BalloonTipClicked+=(_,_)=>RestoreTray();
            Overlay.DesktopNotify=message=>{
                try { tray?.ShowBalloonTip(4000,"RobloxTools",message,Forms.ToolTipIcon.Info); }
                catch (System.ComponentModel.Win32Exception) { }
            };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException or
            System.IO.IOException or System.Runtime.InteropServices.ExternalException)
        {
            DisposeTray();
            TrayButton.IsEnabled=Overlay.Desktop.IsEnabled=false;
            TrayButton.ToolTip=Overlay.Desktop.ToolTip="Windows tray unavailable";
        }
    }

    internal void PopulateLayouts(Forms.ToolStripMenuItem menu)
    {
        while (menu.DropDownItems.Count>0) menu.DropDownItems[0].Dispose();
        menu.Enabled=!launching && !busy && IsEnabled && Modal.Visibility!=Visibility.Visible;
        foreach (var mode in new[]{"Grid","Columns","Rows"})
            menu.DropDownItems.Add(mode,null,(_,_)=>TrayLayout(mode));
        foreach (var entry in entries.Where(x=>x.Desk?.Slots.Length>0))
        {
            if (menu.DropDownItems.Count==3) menu.DropDownItems.Add(new Forms.ToolStripSeparator());
            menu.DropDownItems.Add(entry.Name.Replace("&","&&"),null,(_,_)=>TrayLayout(entry.Name,entry.Desk));
        }
    }

    async void TrayLayout(string mode,Workspace? workspace=null)
    {
        if (launching || busy || !IsEnabled || Modal.Visibility==Visibility.Visible) return;
        try
        {
            Overlay.Sync(GameWindow.List());
            string note;
            if (Overlay.Busy || Overlay.Clients.Any(c=>c.Attached))
                note="Finish editing and detach clients before resizing.";
            else if (workspace==null) note=Session.Arrange(mode);
            else
            {
                Session.AutoGrid.IsChecked=false;
                int moved=await Overlay.RestoreSlots(workspace,layoutOnly:true);
                note=$"Layout restored for {moved} of {workspace.Slots.Length} windows.";
            }
            Session.LayoutNote.Text=note;
            Overlay.DesktopNotify?.Invoke(note);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { Overlay.DesktopNotify?.Invoke("Could not arrange Player windows."); }
    }

    internal void PopulateShortcuts(Forms.ToolStripMenuItem menu)
    {
        while (menu.DropDownItems.Count > 0) menu.DropDownItems[0].Dispose();
        menu.Enabled = !launching && !busy && Modal.Visibility != Visibility.Visible;
        foreach (var entry in entries.Where(x => x.Quick != null))
        {
            string label = $"{entry.Name}   ·   {ShortcutDescription(entry)}".Replace("&", "&&");
            menu.DropDownItems.Add(label, null, (_, _) => OpenTrayShortcut(entry));
        }
        if (menu.DropDownItems.Count > 0) menu.DropDownItems.Add(new Forms.ToolStripSeparator());
        menu.DropDownItems.Add("Manage shortcuts…", null, (_, _) => OpenTrayShortcut(null));
    }

    void OpenTrayShortcut(SavedEntry? entry)
    {
        RestoreTray();
        if (launching || busy || Modal.Visibility == Visibility.Visible) return;
        PageClick(AccountsTab, new());
        if (FavoritesPanel.Visibility == Visibility.Visible) HideFavorites(this, new());
        OpenTools(new System.Windows.Controls.Button { Tag = "Quick" }, new());
        if (entry != null) RunShortcut(entry);
    }

    void ToTray(object sender,RoutedEventArgs e)
    {
        if (tray==null) return;
        restoreState=WindowState;
        WindowState=WindowState.Minimized;
        Hide();
    }

    internal void RestoreTray()
    {
        if (!IsVisible)
        {
            Show();
            WindowState=restoreState;
            RefreshLauncher();
        }
        if (WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        Activate();
        Overlay.UpdatePreviewStorage();
    }

    void DisposeTray()
    {
        Overlay.DesktopNotify=null;
        if (tray!=null)
        {
            tray.Visible=false;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            tray=null;
        }
        trayIcon?.Dispose();
        trayIcon=null;
    }
}
