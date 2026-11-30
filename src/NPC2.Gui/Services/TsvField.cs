namespace NPC2.Gui.Services;

internal static class TsvField
{
    public static string Clean(string? field) =>
        (field ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
