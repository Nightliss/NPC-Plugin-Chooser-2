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
        JSONhandler<Settings>.SaveJSONFile(saved, _path, out bool ok, out string? error);
        ok.Should().BeTrue(error);

        Settings loaded = SettingsLoader.Load(_path, out bool fresh);

        fresh.Should().BeFalse();
        loaded.SelectedAppearanceMods.Should().ContainKey(npc).WhoseValue.Should().Be(("Mod", npc));
        loaded.MugshotBackgroundColor.Should().Be(RgbaColor.FromRgb(1, 2, 3));
        File.ReadAllText(_path).Should().Contain("#FF010203");
    }
}
