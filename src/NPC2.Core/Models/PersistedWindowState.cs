namespace NPC2.Core.Models;

/// <summary>Numeric values match WPF's WindowState so existing Settings.json files read back unchanged.</summary>
public enum PersistedWindowState
{
    Normal = 0,
    Minimized = 1,
    Maximized = 2
}
