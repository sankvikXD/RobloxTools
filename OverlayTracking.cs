using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RobloxTools;

public partial class OverlayPage
{
    internal Action<string>? DesktopNotify;
    readonly ObservableCollection<MatchEntry> matches=[];

    static Visibility Show(bool yes)=>yes ? Visibility.Visible : Visibility.Collapsed;

    internal void OpenRegions(object sender,RoutedEventArgs e)
    {
        if (Selected==null || picking) return;
        LivePanel.Visibility=Visibility.Collapsed;
        RegionsPanel.Visibility=Visibility.Visible;
        RegionNote.Text="Select only the number, without a rate or capacity. Click Done to start from Overlay.";
        RefreshRegions();
    }

    static List<TrackedRegion> Selections(OverlayClient client)
    {
        if (client.Preview==null) client.SetStorage(client.Eco,true);
        var list=client.Regions.ToList();
        if (list.Count>0) list[0].Preview=client.Preview;
        return list;
    }

    async void AddRegion(object sender,RoutedEventArgs e)
    {
        if (Selected is {} c && c.Regions.Count<OverlayClient.MaxAreas)
            await Pick(c,sender==AddNumber,c.Regions.Count);
    }
    async void RedrawRegion(object sender,RoutedEventArgs e)
    {
        if (Selected is {Attached:true} c) await Pick(c,c.Regions[c.Viewed].Numeric,c.Viewed);
    }

    void RemoveRegion(object sender,RoutedEventArgs e)
    {
        if (Selected is not {Attached:true,Running:false} c || picking) return;
        var list=Selections(c);
        list.RemoveAt(c.Viewed);
        if (list.Count==0) c.Detach();
        else if (list[0].Preview==null) { RegionNote.Text="No preview available. Detach and select the regions again."; return; }
        else c.ReplaceRegions(c.Width,c.Height,list);
        RegionNote.Text="Region removed. Review the remaining areas before starting.";
        Update();
    }

    NumberTracker? editingNumber;
    bool below;
    internal void EditTriggers(object sender,RoutedEventArgs e)
    {
        if (Selected is not {Attached:true,Running:false} c || c.Regions[c.Viewed].Tracker is not {} tracker) return;
        editingNumber=tracker;
        TriggerTitle.Text=$"{c.Name}  ·  Region {c.Viewed+1} alerts";
        ThresholdValue.Text=tracker.Rule.Target?.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture)??"";
        below=tracker.Rule.Below;
        Direction.Content=below ? "At most" : "At least";
        IdleMinutes.Text=tracker.Rule.IdleMinutes==0 ? "" : tracker.Rule.IdleMinutes.ToString();
        TriggerNote.Text="Blank disables a rule. Alerts use history, Desktop and the configured webhook with the main ping. Numbers are sent as text only.";
        TriggerEditor.Visibility=Visibility.Visible;
        RegionView.IsEnabled=RegionRows.IsEnabled=false;
        ThresholdValue.Focus();
    }

    void FlipThreshold(object sender,RoutedEventArgs e)
    {
        below=!below;
        Direction.Content=below ? "At most" : "At least";
    }

    void CloseTriggers()
    {
        editingNumber=null;
        TriggerEditor.Visibility=Visibility.Collapsed;
        RegionView.IsEnabled=RegionRows.IsEnabled=true;
    }
    void CancelTriggers(object sender,RoutedEventArgs e)=>CloseTriggers();

    internal void ApplyTriggers(object sender,RoutedEventArgs e)
    {
        if (Selected is not {Attached:true,Running:false} c || editingNumber==null ||
            c.Regions[c.Viewed].Tracker!=editingNumber) { CloseTriggers(); return; }
        string raw=ThresholdValue.Text.Trim();
        var target=NumberTracker.Parse(raw);
        if (raw.Length>0 && (target==null || !(char.IsAsciiDigit(raw[0]) || raw[0]=='-' || raw[0]=='+')))
        { TriggerNote.Text="Enter a numeric target such as 1500000 or 1.5M, or clear the field."; return; }
        int idle=0;
        if (IdleMinutes.Text.Trim().Length!=0 && (!int.TryParse(IdleMinutes.Text,out idle) || idle is <1 or >1440))
        { TriggerNote.Text="Enter 1–1440 minutes or leave idle detection blank."; return; }
        editingNumber.Rule=new(target,below,idle);
        RegionNote.Text=editingNumber.Rule.Enabled ? "Number alerts configured. Save a place preset to keep these rules." : "Number alerts off for this region.";
        CloseTriggers();
        RefreshRegions();
    }

    void ResetTracker(object sender,RoutedEventArgs e)
    {
        if (Selected is {Attached:true} c) c.Regions[c.Viewed].Tracker?.Reset();
        RefreshRegions();
    }

    void RefreshRegions()
    {
        var client=Selected;
        int n=client?.Regions.Count??0;
        if (editingNumber!=null && (client==null || n==0 || client.Regions[client.Viewed].Tracker!=editingNumber))
            CloseTriggers();
        RegionsTitle.Text=client==null ? "Regions" : $"{client.Name}  ·  Regions  {n}/{OverlayClient.MaxAreas}";
        bool edit=client is {Running:false} && !picking;
        AddNumber.IsEnabled=AddPhraseArea.IsEnabled=edit && n<OverlayClient.MaxAreas;
        Redraw.IsEnabled=RemoveArea.IsEnabled=edit && n>0;
        RegionView.Visibility=Show(n>0);
        RegionGuide.Visibility=Show(n==0);
        RegionGuide.Text=client==null ? "Open a Player window first." : "Use + Text for alerts or + Number for earnings.";
        while (RegionRows.Children.Count>n) RegionRows.Children.RemoveAt(n);
        if (client==null || n==0)
        {
            RegionImage.Source=null;
            RegionText.Clear();
            return;
        }
        for (int i=0;i<n;i++)
        {
            if (i>=RegionRows.Children.Count)
            {
                var button=new Button { Tag=i,Height=38,Margin=new(0,0,0,5),Padding=new(4,0,4,0),FontSize=12 };
                button.Click+=(_,_)=>{
                    if (Selected is not {} c || picking) return;
                    c.Viewed=(int)button.Tag;
                    RefreshRegions();
                };
                RegionRows.Children.Add(button);
            }
            var row=(Button)RegionRows.Children[i];
            row.Style=(Style)FindResource(i==client.Viewed ? "primary" : "ghost");
            var r=client.Regions[i];
            row.Content=$"{i+1}   ·   {(r.Numeric ? "Number" : "Text")}   ·   {r.Area.Width} × {r.Area.Height}";
        }
        var region=client.Regions[client.Viewed];
        RegionLabel.Text=$"Region {client.Viewed+1}  ·  {(region.Numeric ? "Number" : "Text")}";
        RegionImage.Source=client.Viewed==0 ? client.Preview : region.Preview;
        RegionText.Visibility=Show(!region.Numeric);
        Earnings.Visibility=Show(region.Numeric);
        if (RegionText.Text!=region.Text) RegionText.Text=region.Text;
        if (region.Tracker is not {} tracker)
        {
            Reading.Text="All active phrase rules apply here.";
            return;
        }
        TriggersButton.IsEnabled=edit;
        TriggersButton.Content=tracker.Rule.Enabled ? "Triggers · On" : "Triggers";
        TriggersButton.ToolTip=client.Running ? "Stop this client to edit triggers" : "Number threshold and idle alerts";
        Reading.Text=tracker.Confirming ? "Checking an unusual change…" :
            tracker.Invalid ? (tracker.Current==null ? "Unclear number · check the area" : "Unclear number · last valid value retained") :
            $"OCR   {region.Text.ReplaceLineEndings(" ")}   ·   {tracker.Active.Elapsed:hh\\:mm\\:ss} active";
        Total.Text=tracker.Current is decimal balance ? $"Current   {NumberTracker.Compact(balance)}" : "Waiting for a number";
        Total.ToolTip=tracker.Current?.ToString("#,0.######");
        Net.Text=tracker.Current==null ? "—" : NumberTracker.Compact(tracker.Net);
        Net.ToolTip=tracker.Current==null ? null : tracker.Net.ToString("#,0.######");
        Minute.Text=tracker.RateLabel(60);
        Hour.Text=tracker.RateLabel(3600);
        Minute.ToolTip=tracker.Ready ? tracker.Rate(60).ToString("#,0.##") : null;
        Hour.ToolTip=tracker.Ready ? tracker.Rate(3600).ToString("#,0.##") : null;
        var samples=tracker.Samples;
        bool flat=samples.Count>0 && samples.Min()==samples.Max();
        FlatTrend.Visibility=Show(flat);
        Trend.Points=new PointCollection(samples.Select((value,i)=>new Point(i,(double)(tracker.Start-value))));
        Trend.Visibility=Show(!flat && samples.Count>1);
    }

    internal void OpenAlerts(object sender,RoutedEventArgs e)
    {
        LivePanel.Visibility=Visibility.Collapsed;
        AlertsPanel.Visibility=Visibility.Visible;
        RefreshAlerts();
    }

    void DeliveryChanged(object sender,RoutedEventArgs e)
    {
        if (UploadImages==null || AlertsNote==null) return;
        bool enabled=UseDiscord.IsChecked==true;
        UploadImages.IsEnabled=enabled;
        UploadImages.Opacity=enabled ? 1 : .45;
        if (!enabled) UploadImages.IsChecked=false;
        Hook.IsEnabled=Ping.IsEnabled=enabled && monitors.Count==0;
        HookLabel.Text=!enabled ? "Discord off · local only" : UploadImages.IsChecked==true ?
            "Discord · send screenshots" : "Discord webhook";
        AlertsNote.Text=enabled && UploadImages.IsChecked==true ?
            "Discord will receive the entire matching text region. Exclude chat, codes and private details." :
            "Save crops keeps images in RAM. Send crops shares them with Discord. Stop monitoring to edit.";
    }

    internal void Record(MatchEntry entry)
    {
        matches.Insert(0,entry);
        while (matches.Count>50 || matches.Sum(m=>m.Image?.Length??0)>8*1024*1024) matches.RemoveAt(matches.Count-1);
        AlertsButton.Content=$"Alerts · {matches.Count}";
        if (AlertsPanel.Visibility==Visibility.Visible) RefreshAlerts();
    }

    void RefreshAlerts()
    {
        NoMatches.Visibility=Show(matches.Count==0);
        if (Matches.SelectedIndex<0 && matches.Count>0) Matches.SelectedIndex=0;
        SelectedMatch(this,null);
    }

    void SelectedMatch(object sender,SelectionChangedEventArgs? e)
    {
        var item=Matches.SelectedItem as MatchEntry;
        AlertTitle.Text=item?.Message??"Match preview";
        AlertTitle.ToolTip=item?.Message;
        AlertPhrase.Text=item==null ? "" : $"Rule · {item.Phrase}";
        AlertPhrase.ToolTip=item?.Phrase;
        if (!ReferenceEquals(AlertImage.Tag,item))
        {
            AlertImage.Tag=item;
            AlertImage.Source=item?.Decode();
        }
        NoImage.Visibility=Show(AlertImage.Source==null);
    }

    internal void ClearAlerts(object sender,RoutedEventArgs e)
    {
        matches.Clear();
        AlertsButton.Content="Alerts";
        RefreshAlerts();
    }
}
