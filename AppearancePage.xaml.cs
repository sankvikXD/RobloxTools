using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RobloxTools;

public partial class AppearancePage : UserControl
{
    internal string? Folder;
    internal Action? Done;
    Appearance saved=Appearance.Default, draft=Appearance.Default;

    public AppearancePage()
    {
        InitializeComponent();
        foreach (var theme in Appearance.Themes)
        {
            var preview=new StackPanel { Width=94 };
            var bar=new Border { Height=4,Width=28,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new(2) };
            bar.SetResourceReference(Border.BackgroundProperty,"accent");
            preview.Children.Add(bar);
            var row=new Grid { Height=27,Margin=new(0,6,0,7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width=new(30) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new Border { Background=BrushFor(theme.Panel),CornerRadius=new(4),Margin=new(0,0,4,0) });
            var card=new Border { Background=BrushFor(theme.Button),CornerRadius=new(4) };
            Grid.SetColumn(card,1);
            row.Children.Add(card);
            preview.Children.Add(row);
            preview.Children.Add(new TextBlock { Text=theme.Name,HorizontalAlignment=HorizontalAlignment.Center,FontSize=12 });
            var button=new Button { Tag=theme,Content=preview,Height=88,Margin=new(4,0,4,0),Padding=new(0),
                Background=BrushFor(theme.Canvas),BorderThickness=new(2) };
            System.Windows.Automation.AutomationProperties.SetName(button,theme.Name);
            button.Click+=(_,_)=>Preview(draft with { Theme=theme });
            ThemeChoices.Children.Add(button);
        }
        foreach (var (name,hex) in new[]{("Mint","#A4D9C9"),("Sky","#79C6FF"),("Iris","#ABA4FF"),
            ("Orchid","#DF9AFF"),("Rose","#FF94B3"),("Peach","#FFAB81"),("Gold","#F4D265"),("Lime","#B5E483")})
        {
            var button=new Button { Tag=hex,Width=36,Height=34,Margin=new(0,0,7,0),ToolTip=name,
                Padding=new(0),Background=Brushes.Transparent,
                Content=new Ellipse { Width=21,Height=21,Fill=BrushFor(hex) } };
            System.Windows.Automation.AutomationProperties.SetName(button,name);
            button.Click+=(_,_)=>HexInput.Text=hex;
            Swatches.Children.Add(button);
        }
    }

    static Brush BrushFor(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    internal void Begin()
    {
        saved=Folder==null ? Appearance.Default : Appearance.Load(Folder);
        Set(saved);
    }

    void Set(Appearance choice)
    {
        draft=choice;
        HexInput.Text=choice.Hex;
        Preview(choice);
    }

    void Preview(Appearance choice)
    {
        draft=choice;
        draft.Apply();
        foreach (Button b in ThemeChoices.Children)
            b.BorderBrush=(Brush)FindResource(Equals(b.Tag,draft.Theme) ? "accent" : "line");
        foreach (Button b in Swatches.Children)
            b.BorderBrush=(string)b.Tag==draft.Hex ? (Brush)FindResource("accent") : Brushes.Transparent;
        SaveButton.IsEnabled=Appearance.TryColor(HexInput.Text,out _);
        Hint.Foreground=SaveButton.IsEnabled ? (Brush)FindResource("muted") : Brushes.LightSalmon;
        Hint.Text=SaveButton.IsEnabled ? "Live preview · Esc cancels changes." : "Use six hex digits, for example #A4D9C9.";
    }

    void HexChanged(object sender,TextChangedEventArgs e)
    {
        Preview(Appearance.TryColor(HexInput.Text,out var color) ? draft with { Accent=color } : draft);
    }

    void Reset(object sender,RoutedEventArgs e)=>Set(Appearance.Default);
    internal void Revert()=>saved.Apply();
    void CancelClick(object sender,RoutedEventArgs e)=>Done?.Invoke();
    internal void Save(object sender,RoutedEventArgs e)
    {
        if (!SaveButton.IsEnabled) return;
        try
        {
            if (Folder!=null) draft.Save(Folder);
            saved=draft;
            Done?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Hint.Foreground=Brushes.LightSalmon;
            Hint.Text="Could not save your theme. Check folder permissions.";
        }
    }
}
