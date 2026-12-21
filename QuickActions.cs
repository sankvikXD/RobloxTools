using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace RobloxTools;

public partial class SessionPage
{
    const int FirstId=890;
    const string Help="Global shortcuts work while the launcher is in the tray. Use Clear to release a shortcut.";
    static readonly string[] labels=["Show launcher / hide to tray","Toggle Mini Monitor","Start all attached clients","Open Overlay"];
    readonly Button[] keyButtons=new Button[labels.Length];
    readonly int[] shortcuts=new int[labels.Length];
    readonly int[] registered=new int[labels.Length];
    int recording=-1;
    nint owner;
    string? shortcutFile;
    internal Action<int>? ActionRequested;

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);

    internal static bool ValidKey(int code)
    {
        int vk=code & 255, mods=code>>8;
        return mods is >=1 and <=7 && (mods & 3)!=0 && vk!=0x77 &&
            (vk is >=0x41 and <=0x5a or >=0x30 and <=0x39 or >=0x70 and <=0x7a);
    }

    static string KeyName(int code)
    {
        if (code==0) return "Set shortcut";
        int mods=code>>8, vk=code&255;
        return ((mods&2)!=0 ? "Ctrl + " : "")+((mods&1)!=0 ? "Alt + " : "")+
            ((mods&4)!=0 ? "Shift + " : "")+(vk>=112 ? $"F{vk-111}" : ((char)vk).ToString());
    }

    void InitActions(string? root)
    {
        ShortcutNote.Text=Help;
        if (root!=null)
        {
            shortcutFile=Path.Combine(root,"shortcuts.txt");
            try
            {
                if (File.Exists(shortcutFile))
                {
                    var lines=File.ReadAllLines(shortcutFile);
                    for (int i=0;i<Math.Min(lines.Length,labels.Length);i++)
                        if (int.TryParse(lines[i],out var code) && ValidKey(code)) shortcuts[i]=code;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { ShortcutNote.Text="Could not read saved shortcuts."; }
        }
        for (int i=0;i<labels.Length;i++)
        {
            int index=i;
            var row=new DockPanel { Height=44 };
            var clear=new Button { Style=(Style)FindResource("ghost"),Content="Clear",Height=30,Width=68 };
            clear.Click+=(_,_)=>{ CancelRecording(); Assign(index,0); };
            DockPanel.SetDock(clear,Dock.Right);
            row.Children.Add(clear);
            var button=keyButtons[i]=new Button { Width=198,Height=32,Content=KeyName(shortcuts[i]),FontSize=12 };
            DockPanel.SetDock(button,Dock.Right);
            button.Click+=(_,_)=>{
                CancelRecording();
                recording=index;
                button.Focus();
                button.Content="Press keys…";
                ShortcutNote.Text="Ctrl or Alt + key. Shift is optional. F8 is reserved for Stop all.";
            };
            button.LostKeyboardFocus+=(_,_)=>{ if (recording==index) CancelRecording(); };
            row.Children.Add(button);
            row.Children.Add(new TextBlock { Text=labels[i],Style=(Style)FindResource("h2") });
            ShortcutRows.Children.Add(row);
        }
    }

    internal void OpenActions(object sender,RoutedEventArgs e)
    {
        Summary.Visibility=Visibility.Collapsed;
        ActionsPanel.Visibility=Visibility.Visible;
    }

    void CancelRecording()
    {
        if (recording<0) return;
        keyButtons[recording].Content=KeyName(shortcuts[recording]);
        recording=-1;
        ShortcutNote.Text=Help;
    }

    internal bool CaptureShortcut(KeyEventArgs e)
    {
        if (recording<0) return false;
        var key=e.Key==Key.System ? e.SystemKey : e.Key;
        if (key==Key.F8) { CancelRecording(); return false; }
        if (key==Key.Tab) { CancelRecording(); return false; }
        e.Handled=true;
        if (key==Key.Escape) { CancelRecording(); return true; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift || e.IsRepeat)
            return true;
        int code=((int)Keyboard.Modifiers<<8)|KeyInterop.VirtualKeyFromKey(key);
        if (!ValidKey(code))
        {
            ShortcutNote.Text="Use Ctrl or Alt with A–Z, 0–9 or F1–F11 except F8.";
            return true;
        }
        int index=recording;
        CancelRecording();
        Assign(index,code);
        return true;
    }

    internal void RegisterActions(nint handle)
    {
        owner=handle;
        HwndSource.FromHwnd(owner).AddHook(OnShortcut);
        for (int i=0;i<labels.Length;i++)
            if (shortcuts[i]!=0 && !Bind(i,shortcuts[i]))
            {
                keyButtons[i].Content=KeyName(shortcuts[i])+" · busy";
                ShortcutNote.Text="A saved shortcut is unavailable. Choose a different combination.";
            }
    }

    // Register the replacement before releasing the old shortcut on conflict.
    bool Bind(int index,int code)
    {
        if (owner==0) return false;
        if (code==shortcuts[index] && registered[index]!=0) return true;
        int id=FirstId+index*2;
        if (registered[index]==id) id++;
        if (code!=0 && !RegisterHotKey(owner,id,(uint)(code>>8)|0x4000,(uint)(code&255))) return false;
        if (registered[index]!=0) UnregisterHotKey(owner,registered[index]);
        registered[index]=code==0 ? 0 : id;
        shortcuts[index]=code;
        return true;
    }

    internal void Assign(int index,int code)
    {
        if (code!=0 && !ValidKey(code)) return;
        if (!Bind(index,code)) { ShortcutNote.Text="Shortcut in use. Try another combination."; return; }
        keyButtons[index].Content=KeyName(code);
        ShortcutNote.Text=code==0 ? "Shortcut cleared." : $"{labels[index]}  ·  {KeyName(code)}";
        if (shortcutFile==null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutFile)!);
            File.WriteAllLines(shortcutFile+".new",shortcuts.Select(x=>x.ToString()));
            File.Move(shortcutFile+".new",shortcutFile,true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ShortcutNote.Text="Changed for this session only. Could not save shortcuts."; }
    }

    internal nint OnShortcut(nint h,int msg,nint id,nint param,ref bool handled)
    {
        if (msg!=0x312 || id==0 || owner!=h) return 0;
        int index=Array.IndexOf(registered,(int)id);
        if (index<0) return 0;
        handled=true;
        if (recording<0) ActionRequested?.Invoke(index);
        else { CancelRecording(); ShortcutNote.Text="This shortcut is already assigned."; }
        return 0;
    }

    void UnregisterActions()
    {
        if (owner==0) return;
        foreach (int id in registered) if (id!=0) UnregisterHotKey(owner,id);
        HwndSource.FromHwnd(owner)?.RemoveHook(OnShortcut);
        owner=0;
    }
}
