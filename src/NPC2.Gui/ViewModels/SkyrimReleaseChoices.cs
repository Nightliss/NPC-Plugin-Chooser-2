using Mutagen.Bethesda.Skyrim;

namespace NPC2.Gui.ViewModels;

public static class SkyrimReleaseChoices
{
    public static IReadOnlyList<SkyrimRelease> All { get; } = Enum.GetValues<SkyrimRelease>();
}
