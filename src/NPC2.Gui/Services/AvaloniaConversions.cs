using Avalonia.Controls;
using Avalonia.Media;
using NPC2.Core.Models;

namespace NPC2.Gui.Services;

public static class AvaloniaConversions
{
    public static Color ToAvalonia(this RgbaColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    public static RgbaColor ToRgba(this Color c) => RgbaColor.FromArgb(c.A, c.R, c.G, c.B);

    public static WindowState ToAvalonia(this PersistedWindowState s) => (WindowState)(int)s;

    public static PersistedWindowState ToPersisted(this WindowState s) => (PersistedWindowState)(int)s;
}
