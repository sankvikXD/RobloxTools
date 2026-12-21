using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace RobloxTools;

internal sealed record Palette(string Name,string Canvas,string Panel,string Field,string Button,string Edge);
internal sealed record Appearance(Palette Theme,Color Accent)
{
    internal static readonly Palette[] Themes = [
        new("Graphite","#202125","#26282D","#1B1C20","#303238","#42454D"),
        new("Midnight","#101827","#182339","#0B1221","#243450","#364966"),
        new("Dusk","#211927","#302437","#19121F","#43314C","#574361"),
        new("Pine","#101F1D","#192C28","#0C1716","#253D36","#3C554E"),
        new("Carbon","#070708","#141416","#050506","#232326","#363639")
    ];
    internal static readonly Appearance Default = new(Themes[0],Color.FromRgb(164,217,201));
    internal string Hex => $"#{Accent.R:X2}{Accent.G:X2}{Accent.B:X2}";

    internal static bool TryColor(string input,out Color color)
    {
        color=default;
        var hex=input.AsSpan();
        if (hex.StartsWith("#")) hex=hex[1..];
        if (hex.Length!=6 || !uint.TryParse(hex,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var rgb))
            return false;
        color=Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
        return true;
    }

    internal static Appearance Load(string root)
    {
        try
        {
            var file=Path.Combine(root,"appearance.txt");
            if (File.Exists(file) && File.ReadAllLines(file) is [var name,var hex] &&
                Themes.FirstOrDefault(t=>t.Name==name) is {} theme && TryColor(hex,out var color))
                return new(theme,color);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Default;
    }

    internal void Save(string root)
    {
        Directory.CreateDirectory(root);
        var file=Path.Combine(root,"appearance.txt");
        File.WriteAllLines(file+".new",[Theme.Name,Hex]);
        File.Move(file+".new",file,true);
    }

    internal void Apply()
    {
        var resources=Application.Current.Resources;
        static Color Parse(string hex)=>(Color)ColorConverter.ConvertFromString(hex);
        void Set(string key,Color color)
        {
            if (resources[key] is SolidColorBrush old && old.Color==color) return;
            var brush=new SolidColorBrush(color);
            brush.Freeze();
            resources[key]=brush;
        }
        Color canvas=Parse(Theme.Canvas);
        Set("canvas",canvas);
        canvas.A=242;
        Set("floating",canvas);
        Set("panel",Parse(Theme.Panel));
        Set("inputSurface",Parse(Theme.Field));
        Set("controlSurface",Parse(Theme.Button));
        Set("line",Parse(Theme.Edge));
        Set("accentFill",Accent);
        // Keep the chosen fill exact. Only lighten small accents on dark surfaces.
        static double Light(Color c)=>0.2126*c.ScR+0.7152*c.ScG+0.0722*c.ScB;
        Set("onAccent",Light(Accent)>0.179 ? Colors.Black : Colors.White);
        Color mark=Accent;
        while (Light(mark)<0.36)
            mark=Color.FromRgb((byte)((mark.R*4+255)/5),(byte)((mark.G*4+255)/5),(byte)((mark.B*4+255)/5));
        Set("accent",mark);
        resources["graphTint"]=mark;
        mark.A=42;
        Set("selection",mark);
    }
}
