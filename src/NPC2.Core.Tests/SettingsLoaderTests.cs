using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class SettingsLoaderTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"Npc2Settings_{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void SavedSettingsReadBackWithFormKeyKeysAndColors()
    {
        var npc = FormKey.Factory("000800:Some.esp");
        var saved = new Settings
        {
            OutputPluginName = "Out",
            SelectedAppearanceMods = new() { [npc] = ("Mod", npc) },
            MugshotBackgroundColor = RgbaColor.FromRgb(1, 2, 3),
        };
        JSONhandler.SaveJSONFile<Settings>(saved, _path, out bool ok, out string? error);
        ok.Should().BeTrue(error);

        Settings loaded = SettingsLoader.Load(_path, out bool fresh);

        fresh.Should().BeFalse();
        loaded.SelectedAppearanceMods.Should().ContainKey(npc).WhoseValue.Should().Be(("Mod", npc));
        loaded.MugshotBackgroundColor.Should().Be(RgbaColor.FromRgb(1, 2, 3));
        File.ReadAllText(_path).Should().Contain("#FF010203");
    }

    [Fact]
    public void RemovedRendererKeyLoadsAndRoundTrips()
    {
        File.WriteAllText(_path, "{\"OutputPluginName\":\"Out\",\"SelectedRenderer\":\"LegacyPortraitCreator\"}");

        Settings loaded = SettingsLoader.Load(_path, out bool fresh);
        JSONhandler.SaveJSONFile<Settings>(loaded, _path, out bool ok, out string? error);

        fresh.Should().BeFalse();
        loaded.OutputPluginName.Should().Be("Out");
        ok.Should().BeTrue(error);
        File.ReadAllText(_path).Should().Contain("LegacyPortraitCreator");
        SettingsLoader.Load(_path, out _).OutputPluginName.Should().Be("Out");
    }

    [Fact]
    public void AutoGenerationKeepsItsOldJsonName()
    {
        File.WriteAllText(_path, "{\"UsePortraitCreatorFallback\":true}");

        Settings loaded = SettingsLoader.Load(_path, out _);
        JSONhandler.SaveJSONFile<Settings>(loaded, _path, out bool ok, out string? error);

        loaded.UseAutoGeneration.Should().BeTrue();
        ok.Should().BeTrue(error);
        File.ReadAllText(_path).Should().Contain("\"UsePortraitCreatorFallback\": true");
    }

    [Fact]
    public void RemovedCameraKeysLoadAndRoundTrip()
    {
        File.WriteAllText(_path, "{\"OutputPluginName\":\"Out\",\"SelectedCameraMode\":\"Fixed\",\"VerticalFOV\":31.5,\"CamYaw\":12.5,\"ImageXRes\":512}");

        Settings loaded = SettingsLoader.Load(_path, out _);
        JSONhandler.SaveJSONFile<Settings>(loaded, _path, out bool ok, out string? error);

        loaded.OutputPluginName.Should().Be("Out");
        ok.Should().BeTrue(error);
        string saved = File.ReadAllText(_path);
        saved.Should().Contain("\"SelectedCameraMode\"").And.Contain("\"CamYaw\"").And.Contain("\"ImageXRes\"");
    }

    [Fact]
    public void RemovedPortraitCreatorFieldsLoadKeepTheirValuesAndRoundTrip()
    {
        File.WriteAllText(_path, """
            {
              "OutputPluginName": "Out",
              "SelectedCameraMode": "Relative",
              "SelectedRenderer": "LegacyPortraitCreator",
              "ImageXRes": 640,
              "ImageYRes": 480,
              "CamYaw": 12.5,
              "VerticalFOV": 40
            }
            """);

        Settings loaded = SettingsLoader.Load(_path, out bool fresh);
        JSONhandler.SaveJSONFile<Settings>(loaded, _path, out bool ok, out string? error);

        fresh.Should().BeFalse();
        loaded.OutputPluginName.Should().Be("Out");
        loaded.ExtensionData.Should().ContainKeys("SelectedCameraMode", "SelectedRenderer", "ImageXRes", "ImageYRes", "CamYaw", "VerticalFOV");
        loaded.ExtensionData!["SelectedCameraMode"].ToString().Should().Be("Relative");
        ok.Should().BeTrue(error);
        string saved = File.ReadAllText(_path);
        saved.Should().Contain("\"SelectedCameraMode\": \"Relative\"").And.Contain("LegacyPortraitCreator").And.Contain("12.5");
        SettingsLoader.Load(_path, out _).ExtensionData.Should().ContainKey("SelectedCameraMode");
    }
}
