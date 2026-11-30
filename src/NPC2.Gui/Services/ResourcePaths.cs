namespace NPC2.Gui.Services;

public static class ResourcePaths
{
    public static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Resources");

    public static string Of(string fileName) => Path.Combine(Root, fileName);
}
