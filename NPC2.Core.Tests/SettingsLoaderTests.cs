using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC_Plugin_Chooser_2.BackEnd;
using NPC_Plugin_Chooser_2.Models;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class SettingsLoaderTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"Npc2Settings_{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void SavedSettings_ReadBackWithFormKeyKeysAndColors()
    {
        FormKeyTypeConverter.Register();
        var npc = FormKey.Factory("000800:Some.esp");
        var saved = new Settings
        {
            OutputPluginName = "Out",
            SelectedAppearanceMods = new() { [npc] = ("Mod", npc) },
            MugshotBackgroundColor = RgbaColor.FromRgb(1, 2, 3),
        };
        JSONhandler<Settings>.SaveJSONFile(saved, _path, out var ok, out var error);
        ok.Should().BeTrue(error);

        var loaded = SettingsLoader.Load(_path, out var fresh);

        fresh.Should().BeFalse();
        loaded.SelectedAppearanceMods.Should().ContainKey(npc).WhoseValue.Should().Be(("Mod", npc));
        loaded.MugshotBackgroundColor.Should().Be(RgbaColor.FromRgb(1, 2, 3));
        File.ReadAllText(_path).Should().Contain("#FF010203");
    }
}
