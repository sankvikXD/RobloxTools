using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RobloxTools;

// Keep dashboard space available when the window is too narrow for a sidebar.
public sealed class SectionLayout : DockPanel
{
    bool? sidebar;

    protected override Size MeasureOverride(Size availableSize)
    {
        bool wide = availableSize.Width >= 860;
        if (sidebar != wide && Children.Count > 0 && Children[0] is UniformGrid menu)
        {
            sidebar = wide;
            SetDock(menu, wide ? Dock.Left : Dock.Top);
            menu.Columns = wide ? 1 : menu.Children.Count;
            menu.Rows = wide ? menu.Children.Count : 1;
            menu.Width = wide ? 142 : double.NaN;
            menu.VerticalAlignment = VerticalAlignment.Top;
            menu.Margin = wide ? new Thickness(-10,0,8,0) : new Thickness(0,0,0,7);
        }
        return base.MeasureOverride(availableSize);
    }
}
