namespace NPC2.Core.Services;

public static class AppData
{
    public static string Directory { get; set; } = AppContext.BaseDirectory;

    public static string Combine(string name) => Path.Combine(Directory, name);
}
