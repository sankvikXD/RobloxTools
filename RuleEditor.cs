using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobloxTools;

public partial class OverlayPage
{
    internal string? PresetRoot;
    internal Func<string> CurrentPlace = () => "";
    WatchRule[] extras = [];
    string firstMessage = "";
    int firstCooldown;
    WatchRegion[]? loadedExtra;
    WatchRegion? loadedArea;
    OverlayClient? editing;
    string? confirm;
    readonly List<(TextBox Phrase, TextBox Message, TextBox Ping, TextBox Cooldown)> fields = [];

    internal void EditRules(object sender,RoutedEventArgs e)
    {
        if (Busy) return;
        editing = Selected;
        LivePanel.Visibility = Visibility.Collapsed;
        RulesPanel.Visibility = Visibility.Visible;
        ResetPreset();
        try
        {
            var id = PlayerLauncher.ParsePlace(CurrentPlace());
            PresetPlace.Text = id > 0 ? id.ToString() : "";
        }
        catch (FormatException) { PresetPlace.Clear(); }
        Fill([new(WatchText.Text,firstMessage,Ping.Text,firstCooldown),..extras]);
        RuleScroll.ScrollToTop();
    }

    void ResetPreset()
    {
        loadedArea = null;
        loadedExtra=null;
        confirm = null;
        RestoreArea.Visibility = Visibility.Collapsed;
        AreaInfo.Text = editing is { Attached:true } c ? $"Save with {c.Name} · {c.Regions.Count} region(s)" : "Save rules only · attach a client to include its area";
        Feedback("Apply changes this session. Save preset stores a copy for this place, including ping IDs.");
    }

    void PresetChanged(object sender,TextChangedEventArgs e) => ResetPreset();

    void Feedback(string text,bool error=false)
    {
        RulesNote.Text = text;
        RulesNote.Foreground = error ? Brushes.LightSalmon : (Brush)FindResource("muted");
    }

    void Fill(WatchRule[] rules)
    {
        fields.Clear();
        RuleRows.Children.Clear();
        foreach (var rule in rules) Append(rule);
    }

    void AddRule(object sender,RoutedEventArgs e)
    {
        Append(new(""));
        RuleScroll.ScrollToEnd();
        fields[^1].Phrase.Focus();
    }

    void Append(WatchRule value)
    {
        var row = new Grid { Margin = new(0,0,0,7) };
        foreach (double width in new[]{1,1,.76})
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new(width,GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new(91) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new(34) });
        TextBox Input(string text,string hint,int column)
        {
            var box = new TextBox { Text=text, ToolTip=hint, MaxLength=column==2 ? 64 : 256 };
            System.Windows.Automation.AutomationProperties.SetName(box,hint);
            var border = new Border { Style=(Style)FindResource("field"), Child=box, Margin=new(0,0,6,0) };
            Grid.SetColumn(border,column);
            row.Children.Add(border);
            return box;
        }
        var entry = (Input(value.Phrase,"Word or phrase",0),Input(value.Message,"Custom Discord message",1),Input(value.Ping,"User ID or role:ID",2),
            Input(value.Cooldown.ToString(),"Cooldown in seconds (0–86400)",3));
        fields.Add(entry);
        var remove = new Button { Style=(Style)FindResource("icon"), Content="\uE74D", ToolTip="Remove rule" };
        remove.Click += (_,_) => {
            if (fields.Count == 1) { Fill([new("")]); return; }
            fields.Remove(entry);
            RuleRows.Children.Remove(row);
            AddRuleButton.IsEnabled = true;
        };
        Grid.SetColumn(remove,4);
        row.Children.Add(remove);
        RuleRows.Children.Add(row);
        AddRuleButton.IsEnabled = fields.Count < WatchRule.Limit;
    }

    WatchRule[] ReadRules()
    {
        if (fields.Count==1 && string.IsNullOrWhiteSpace(fields[0].Phrase.Text) &&
            string.IsNullOrWhiteSpace(fields[0].Message.Text) && string.IsNullOrWhiteSpace(fields[0].Ping.Text) &&
            ((editing is {Attached:true} c && c.Regions.All(r=>r.Numeric)) ||
                (editing is not {Attached:true} && loadedArea?.Numeric==true && (loadedExtra??[]).All(r=>r.Numeric)))) return [];
        return WatchRule.Validate(fields.Select(f => new WatchRule(f.Phrase.Text,f.Message.Text,f.Ping.Text,
            string.IsNullOrWhiteSpace(f.Cooldown.Text) ? 0 : int.TryParse(f.Cooldown.Text,out var seconds) ? seconds : -1)));
    }

    internal void ClearRules(object sender,RoutedEventArgs e)
    {
        extras = [];
        firstMessage = "";
        firstCooldown=0;
        WatchText.IsReadOnly = Ping.IsReadOnly = false;
        WatchText.Clear();
        Ping.Clear();
        WatchLabel.Text = "Watch text";
        RulesButton.Content = "Rules & presets";
        RulesButton.ToolTip = null;
        BackToLive(sender,e);
        Note("Session rules cleared. Saved presets are unchanged.");
    }

    internal void BackToLive(object sender,RoutedEventArgs e)
    {
        RuleRows.Children.Clear();
        fields.Clear();
        CloseTriggers();
        editing = null;
        if (Selected!=null) Selected.Viewed=0;
        RegionImage.Source=AlertImage.Source=null;
        AlertImage.Tag=null;
        RegionRows.Children.Clear();
        RegionText.Clear();
        Matches.SelectedIndex=-1;
        AlertsPanel.Visibility=RegionsPanel.Visibility=Visibility.Collapsed;
        DiscordPanel.Visibility = Visibility.Collapsed;
        RulesPanel.Visibility = Visibility.Collapsed;
        LivePanel.Visibility = Visibility.Visible;
        UpdatePreviewStorage();
        Update();
    }

    internal void ApplyRules(object sender,RoutedEventArgs e)
    {
        try
        {
            var rules = ReadRules();
            SetRules(rules);
        }
        catch (FormatException ex) { Feedback(ex.Message,true); }
    }

    internal void SetRules(WatchRule[] rules)
    {
        if (rules.Length==0) { ClearRules(this,new()); return; }
        extras = rules[1..];
        firstMessage = rules[0].Message;
        firstCooldown=rules[0].Cooldown;
        WatchText.Text = rules[0].Phrase;
        Ping.Text = rules[0].Ping;
        RulesButton.Content = $"Rules & presets · {rules.Length}";
        WatchText.IsReadOnly = Ping.IsReadOnly = rules.Length > 1 || firstMessage.Length > 0 || firstCooldown>0;
        WatchLabel.Text = WatchText.IsReadOnly ? "Rule 1 · edit in Rules & presets" : "Watch text";
        RulesButton.ToolTip = string.Join("\n",rules.Select((r,i)=>$"{i+1}. {r.Phrase} → {(r.Message.Length>0?r.Message:r.Phrase)}{(r.Ping.Length>0?" · ping":"")}"));
        ShowMatch();
        BackToLive(this,new());
        Note($"Showing rule 1 of {rules.Length}. Review messages and mentions in Rules & presets before starting.");
    }

    void Preset(string action,Action<string,ulong> operation)
    {
        try
        {
            if (PresetRoot == null) throw new IOException();
            ulong id;
            try { id = PlayerLauncher.ParsePlace(PresetPlace.Text); }
            catch (FormatException) { id = 0; }
            if (id == 0) throw new FormatException("Enter a numeric Place ID first.");
            string path = WatchPreset.FileName(PresetRoot,id);
            if (action != "Load" && File.Exists(path) && confirm != action)
            {
                confirm = action;
                Feedback($"Preset {id} already exists. Click {action} again to confirm.",true);
                return;
            }
            confirm = null;
            operation(PresetRoot,id);
        }
        catch (FormatException ex) { Feedback(ex.Message,true); }
        catch (Exception) { Feedback("Could not read or write this preset. Check the file and Windows profile.",true); }
    }

    internal void SavePreset(object sender,RoutedEventArgs e) => Preset("Save preset",(root,id) => {
        var area=loadedArea;
        var extra=loadedExtra;
        if (editing is { Attached:true } c && languages.Length>0)
        {
            var all=c.Regions.Select(r=>new WatchRegion(c.Width,c.Height,r.Area.X,r.Area.Y,r.Area.Width,r.Area.Height,
                languages[c.LanguageIndex].LanguageTag,r.Numeric,r.Tracker?.Rule)).ToArray();
            area=all[0];
            extra=all[1..];
        }
        new WatchPreset(ReadRules(),area,extra).Save(root,id);
        Feedback($"Saved preset {id}. Click Apply to use these rules.");
    });

    internal void LoadPreset(object sender,RoutedEventArgs e) => Preset("Load",(root,id) => {
        var preset = WatchPreset.Load(root,id);
        Fill(preset.Rules.Length==0 ? [new("")] : preset.Rules);
        RuleScroll.ScrollToTop();
        ResetPreset();
        loadedArea = preset.Region;
        loadedExtra=preset.Additional;
        if (loadedArea != null && editing != null && clients.Contains(editing))
        {
            RestoreArea.Visibility = Visibility.Visible;
            AreaInfo.Text = $"{editing.Name} · {1+(loadedExtra?.Length??0)} region(s) · {loadedArea.Width} × {loadedArea.Height} · {loadedArea.Language}";
        }
        Feedback(RestoreArea.Visibility == Visibility.Visible
            ? "Review pings before Apply. Choosing “Use saved area” changes the selection immediately."
            : "Review messages and pings, then choose Apply to use these rules.");
    });

    void DeletePreset(object sender,RoutedEventArgs e) => Preset("Delete",(root,id) => {
        var path = WatchPreset.FileName(root,id);
        if (!File.Exists(path)) throw new FormatException("No preset saved for this place.");
        File.Delete(path);
        ResetPreset();
        Feedback($"Deleted preset {id}. Current rules are unchanged.");
    });

    async Task ReadRegions(OverlayClient client,WatchRegion region,WatchRegion[]? loadedExtra,int language)
    {
        BitmapSource frame;
        using (var capture = new GameCapture(client.Window))
            frame = await capture.Read(Int32Rect.Empty,lifetime.Token);
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(languages[language]);
        var selections=new List<TrackedRegion>();
        foreach (var saved in new[]{region}.Concat(loadedExtra ?? []))
        {
            var rect=saved.ForSize(frame.PixelWidth,frame.PixelHeight);
            var image = new WriteableBitmap(new CroppedBitmap(frame,rect));
            image.Freeze();
            var text=saved.Numeric ? await Recognition.ReadNumber(image,engine) : await Recognition.Read(image,engine);
            var item=new TrackedRegion(rect,image,text,saved.Numeric);
            if (item.Tracker!=null) item.Tracker.Rule=saved.Trigger??new();
            selections.Add(item);
        }
        if (closed || !clients.Contains(client) || !client.Window.Exists) throw new InvalidOperationException();
        client.LanguageIndex = language;
        client.ReplaceRegions(region.Width,region.Height,selections);
    }

    async void RestoreRegion(object sender,RoutedEventArgs e)
    {
        if (editing is not { } client || loadedArea is not { } region || picking) return;
        int language = Array.FindIndex(languages,l => l.LanguageTag == region.Language);
        if (language < 0) { Feedback("Install the saved OCR language or select a new area.",true); return; }
        if (!clients.Contains(client) || !client.Window.Exists || client.Window.Minimized)
        { Feedback("Restore the selected window first.",true); return; }
        picking = true;
        RulesPanel.IsEnabled = false;
        try
        {
            await ReadRegions(client,region,loadedExtra,language);
            Feedback("Regions applied. Review crops and number triggers in Regions before starting.");
        }
        catch (FormatException ex) { Feedback(ex.Message,true); }
        catch (Exception) { Feedback("Capture failed. Restore the window and try again.",true); }
        finally { picking = false; RulesPanel.IsEnabled = true; Update(); }
    }
}
