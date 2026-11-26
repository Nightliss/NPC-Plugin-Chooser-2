using FluentAssertions;
using NPC2.Core.Services.SetupValidation;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class SteamLibraryLocatorTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "Npc2Steam_" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_home, true);

    private string SteamRoot => Path.Combine(_home, ".local", "share", "Steam");

    private void WriteLibraryFolders(params string[] libraries)
    {
        Directory.CreateDirectory(Path.Combine(SteamRoot, "steamapps"));
        string entries = string.Join("\n", libraries.Select((l, i) => $"\t\"{i}\"\n\t{{\n\t\t\"path\"\t\t\"{l}\"\n\t\t\"label\"\t\t\"\"\n\t}}"));
        File.WriteAllText(Path.Combine(SteamRoot, "steamapps", "libraryfolders.vdf"), $"\"libraryfolders\"\n{{\n{entries}\n}}\n");
    }

    private static string InstallSkyrim(string library, string installDir)
    {
        string steamApps = Path.Combine(library, "steamapps");
        Directory.CreateDirectory(steamApps);
        File.WriteAllText(Path.Combine(steamApps, "appmanifest_489830.acf"),
            $"\"AppState\"\n{{\n\t\"appid\"\t\t\"489830\"\n\t\"installdir\"\t\t\"{installDir}\"\n}}\n");
        string game = Path.Combine(steamApps, "common", installDir);
        Directory.CreateDirectory(game);
        return game;
    }

    [Fact]
    public void GameInstalledInASecondLibraryFromLibraryfoldersVdfIsFound()
    {
        string second = Path.Combine(_home, "games", "SteamLibrary");
        WriteLibraryFolders(SteamRoot, second);
        string game = InstallSkyrim(second, "Skyrim Special Edition");

        SteamLibraryLocator.FindGameFolder(SteamLibraryLocator.SkyrimSpecialEditionAppId, _home).Should().Be(game);
    }

    [Fact]
    public void GameInTheDefaultSteamRootIsFoundWithoutALibraryfoldersVdf()
    {
        Directory.CreateDirectory(SteamRoot);
        string game = InstallSkyrim(SteamRoot, "Skyrim Special Edition");

        SteamLibraryLocator.FindGameFolder(SteamLibraryLocator.SkyrimSpecialEditionAppId, _home).Should().Be(game);
    }

    [Fact]
    public void MissingGameReturnsNull()
    {
        WriteLibraryFolders(SteamRoot, Path.Combine(_home, "empty"));
        Directory.CreateDirectory(Path.Combine(_home, "empty"));

        SteamLibraryLocator.FindGameFolder(SteamLibraryLocator.SkyrimSpecialEditionAppId, _home).Should().BeNull();
    }

    [Fact]
    public void NoSteamInstallReturnsNull()
    {
        Directory.CreateDirectory(_home);

        SteamLibraryLocator.FindGameFolder(SteamLibraryLocator.SkyrimSpecialEditionAppId, _home).Should().BeNull();
    }

    [Fact]
    public void ManifestWithoutAnInstalledFolderReturnsNull()
    {
        Directory.CreateDirectory(SteamRoot);
        string game = InstallSkyrim(SteamRoot, "Skyrim Special Edition");
        Directory.Delete(game);

        SteamLibraryLocator.FindGameFolder(SteamLibraryLocator.SkyrimSpecialEditionAppId, _home).Should().BeNull();
    }

    [Fact]
    public void RootsReachedThroughSymlinksAreListedOnce()
    {
        Directory.CreateDirectory(SteamRoot);
        Directory.CreateDirectory(Path.Combine(_home, ".steam"));
        Directory.CreateSymbolicLink(Path.Combine(_home, ".steam", "steam"), SteamRoot);
        Directory.CreateSymbolicLink(Path.Combine(_home, ".steam", "root"), Path.Combine(_home, ".steam", "steam"));

        SteamLibraryLocator.EnumerateLibraries(_home).Should().ContainSingle();
    }

    [Fact]
    public void GameInTheFlatpakSteamRootIsFound()
    {
        string flatpak = Path.Combine(_home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
        string game = InstallSkyrim(flatpak, "Skyrim Special Edition");

        SteamLibraryLocator.FindGameFolder(SteamLibraryLocator.SkyrimSpecialEditionAppId, _home).Should().Be(game);
    }
}
