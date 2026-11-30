using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Integration;

[Collection(StaticStateGroup.Name)]
public class AppDataSettingsPathTests
{
    [Fact]
    public void SettingsRoundTripThroughAppDataDirectoryAndShareOneFileWithBackupAndRestore()
    {
        using var temp = new TempDir();
        string original = AppData.Directory;
        try
        {
            AppData.Directory = temp.Path;
            var settings = new Settings { TabStyle = "Box" };
            SettingsFile.Save(settings, AppData.Combine("Settings.json"), out bool saved, out string error);
            saved.Should().BeTrue(error);

            SettingsViewModel.LoadSettings().TabStyle.Should().Be("Box");
            Reflect.InvokeStatic<SettingsViewModel, string>("get_SettingsFilePath").Should().Be(AppData.Combine("Settings.json"));
        }
        finally
        {
            AppData.Directory = original;
        }
    }
}
