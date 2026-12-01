using NPC2.Core.Models;

namespace NPC2.Core.Tests;

internal static class SkyrimIniTestSupport
{
    private const string XdgConfigHome = "XDG_CONFIG_HOME";

    public static string WriteIni(string directory, string body)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "skyrim.ini");
        File.WriteAllText(path, body);
        return path;
    }

    public static Settings WithIni(Settings settings, string iniPath)
    {
        settings.SkyrimIniPath = iniPath;
        return settings;
    }

    public static void UseFakeDocuments()
    {
        string root = Path.Combine(Path.GetTempPath(), "Npc2Documents_" + Guid.NewGuid().ToString("N"));
        string documents = Path.Combine(root, "Documents");
        Directory.CreateDirectory(documents);
        File.WriteAllText(Path.Combine(root, "user-dirs.dirs"), $"XDG_DOCUMENTS_DIR=\"{documents}\"\n");
        Environment.SetEnvironmentVariable(XdgConfigHome, root);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
            }
        };
    }

    public static IDisposable WithEnvironment(string root, string? home, string? documentsDir)
    {
        string[] names = { "HOME", XdgConfigHome, "XDG_DOCUMENTS_DIR" };
        string?[] saved = names.Select(Environment.GetEnvironmentVariable).ToArray();
        Environment.SetEnvironmentVariable("HOME", home);
        Environment.SetEnvironmentVariable(XdgConfigHome, root);
        Environment.SetEnvironmentVariable("XDG_DOCUMENTS_DIR", documentsDir);
        return new Restore(() =>
        {
            for (int i = 0; i < names.Length; i++)
            {
                Environment.SetEnvironmentVariable(names[i], saved[i]);
            }
        });
    }

    private sealed class Restore : IDisposable
    {
        private readonly Action _action;

        public Restore(Action action) => _action = action;

        public void Dispose() => _action();
    }
}
