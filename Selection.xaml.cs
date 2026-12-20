using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace RobloxTools;

public partial class Selection : Window
{
    Point start;
    public Int32Rect Area { get; private set; }
    public Selection(BitmapSource image)
    {
        InitializeComponent();
        Frame.Source = image;
    }
    void Cancel(object s, KeyEventArgs e) { if (e.Key == Key.Escape) DialogResult = false; }
    void Begin(object s, MouseButtonEventArgs e)
    {
        start = e.GetPosition(Surface);
        Surface.CaptureMouse();
        Draw(s, e);
    }
    void Draw(object s, MouseEventArgs e)
    {
        if (!Surface.IsMouseCaptured) return;
        var end = e.GetPosition(Surface);
        var r = new Rect(start, new Point(Math.Clamp(end.X, 0, Surface.ActualWidth), Math.Clamp(end.Y, 0, Surface.ActualHeight)));
        Canvas.SetLeft(Box, r.Left);
        Canvas.SetTop(Box, r.Top);
        Box.Width = r.Width;
        Box.Height = r.Height;
        Area = new Int32Rect((int)r.Left, (int)r.Top, (int)r.Width, (int)r.Height);
    }
    void End(object s, MouseButtonEventArgs e)
    {
        if (!Surface.IsMouseCaptured) return;
        Draw(s, e);
        Surface.ReleaseMouseCapture();
        if (Area.Width >= 24 && Area.Height >= 12) DialogResult = true;
        else TitleText.Text = "The selected area is too small. Drag a larger box around the text.";
    }
}
