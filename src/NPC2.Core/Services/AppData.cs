namespace NPC2.Core.Services;

public static class AppData
{
    public static string Directory { get; set; } = AppContext.BaseDirectory;

    public static string DefaultDirectory
    {
        get
        {
            string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrEmpty(dataHome))
            {
                dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            }

            return Path.Combine(dataHome, "npc2");
        }
    }

    public static string Combine(string name) => Path.Combine(Directory, name);
}
