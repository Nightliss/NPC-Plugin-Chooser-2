using System.Windows;
using System.Windows.Media;

namespace NPC_Plugin_Chooser_2.Models;

public static class WpfConversions
{
    public static Color ToWpf(this RgbaColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);
    public static RgbaColor ToRgba(this Color c) => RgbaColor.FromArgb(c.A, c.R, c.G, c.B);
    public static WindowState ToWpf(this PersistedWindowState s) => (WindowState)(int)s;
    public static PersistedWindowState ToPersisted(this WindowState s) => (PersistedWindowState)(int)s;
}
