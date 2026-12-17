using System.Windows;
using System.Windows.Media;

namespace MiaoShell;

public static class ThemeManager
{
    private static readonly Dictionary<string, (string Dark, string Light)> Palette = new()
    {
        ["Bg"] = ("#0B0E13", "#F3F6FB"),
        ["Bg2"] = ("#10151C", "#EEF2F8"),
        ["Panel"] = ("#141A22", "#FFFFFF"),
        ["Panel2"] = ("#18202A", "#F4F7FC"),
        ["PanelHover"] = ("#1D2735", "#E7EDF6"),
        ["Border"] = ("#222C3A", "#E2E8F1"),
        ["Border2"] = ("#2C3949", "#CFD9E6"),
        ["Text"] = ("#E6ECF5", "#17202E"),
        ["Muted"] = ("#8B98AB", "#5B6B83"),
        ["Faint"] = ("#5D6B7E", "#90A0B8"),
        ["Accent"] = ("#7C5CFF", "#6B4EFF"),
        ["AccentSoft"] = ("#2A2350", "#E9E4FF"),
        ["Ok"] = ("#43D39E", "#1D9E75"),
        ["Danger"] = ("#FF6B6B", "#D64545"),
        ["Warn"] = ("#FFB454", "#C67C1B"),
    };

    public static void Apply(string? theme)
    {
        var light = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        var res = Application.Current.Resources;
        foreach (var (key, colors) in Palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(light ? colors.Light : colors.Dark)!;
            if (res[key] is SolidColorBrush brush)
            {
                if (brush.IsFrozen)
                {
                    res[key] = new SolidColorBrush(color);
                }
                else
                {
                    brush.Color = color;
                }
            }
            else
            {
                res[key] = new SolidColorBrush(color);
            }
        }
    }
}
