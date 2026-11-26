using System.Collections.ObjectModel;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Harness;

/// <summary>
/// Path helpers that stayed on <see cref="ModSettingViewModel"/> (<c>SafeFolderNames</c>, <c>HasAnyAssignedPath</c>,
/// <c>IsPrimaryFolderPath</c>, <c>RemoveFolderPath</c>). The VM is allocated with <see cref="Reflect.Uninitialized{T}"/>
/// so its heavy ReactiveUI constructor never runs.
/// </summary>
public class ModSettingViewModelPureTests
{
    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static HashSet<string> SafeFolderNames(ModSettingViewModel vm, IEnumerable<string>? paths) =>
        // Wrap the single argument in an explicit object[] so a null `paths` is passed as a
        // one-element args array (a null element), not as a null args array.
        Reflect.Invoke<HashSet<string>>(vm, "SafeFolderNames", new object?[] { paths })!;

    private static bool HasAnyAssignedPath(IReadOnlyCollection<string>? paths) =>
        // Explicit args array so a null `paths` is the single argument, not a null args array.
        Reflect.InvokeStatic<ModSettingViewModel, bool>("HasAnyAssignedPath", new object?[] { paths });

    // ------------------------------------------------------------------
    // SafeFolderNames — private instance helper (reads nothing instance-specific)
    // ------------------------------------------------------------------

    [Fact]
    public void SafeFolderNames_ReturnsLeafFolderNames()
    {
        ModSettingViewModel vm = Reflect.Uninitialized<ModSettingViewModel>();
        HashSet<string> names = SafeFolderNames(vm, new[]
        {
            @"C:\Mods\Apachii Hair",
            @"D:\Games\Skyrim\SG Brows"
        });

        names.Should().BeEquivalentTo(new[] { "Apachii Hair", "SG Brows" });
    }

    [Fact]
    public void SafeFolderNames_TrimsTrailingSeparators()
    {
        ModSettingViewModel vm = Reflect.Uninitialized<ModSettingViewModel>();
        HashSet<string> names = SafeFolderNames(vm, new[] { @"C:\Mods\KS Hair\" });
        names.Should().ContainSingle().Which.Should().Be("KS Hair");
    }

    [Fact]
    public void SafeFolderNames_IgnoresBlankEntriesAndIsCaseInsensitiveSet()
    {
        ModSettingViewModel vm = Reflect.Uninitialized<ModSettingViewModel>();
        HashSet<string> names = SafeFolderNames(vm, new[]
        {
            @"C:\Mods\Hair",
            "   ",
            "",
            @"D:\Other\hair" // same leaf name, different case -> deduped by OrdinalIgnoreCase
        });

        names.Should().ContainSingle().Which.Should().BeEquivalentTo("Hair");
    }

    [Fact]
    public void SafeFolderNames_NullInput_ReturnsEmptySet()
    {
        ModSettingViewModel vm = Reflect.Uninitialized<ModSettingViewModel>();
        SafeFolderNames(vm, null).Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // HasAnyAssignedPath — private static helper
    // ------------------------------------------------------------------

    [Fact]
    public void HasAnyAssignedPath_NullCollection_IsFalse()
    {
        HasAnyAssignedPath(null).Should().BeFalse();
    }

    [Fact]
    public void HasAnyAssignedPath_EmptyCollection_IsFalse()
    {
        HasAnyAssignedPath(Array.Empty<string>()).Should().BeFalse();
    }

    [Fact]
    public void HasAnyAssignedPath_OnlyBlankAndSeparatorOnlyPaths_IsFalse()
    {
        // Each entry trims to empty after stripping directory separators / whitespace.
        HasAnyAssignedPath(new[] { "", "   ", "\\", "/" }).Should().BeFalse();
    }

    [Fact]
    public void HasAnyAssignedPath_AnyRealPath_IsTrue()
    {
        HasAnyAssignedPath(new[] { "", @"C:\Mods\Real" }).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // IsPrimaryFolderPath — decides which folder row hides its Browse..., lock and remove buttons
    // ------------------------------------------------------------------

    /// <summary>Builds a ModSettingViewModel without its heavy ctor, seeding only DisplayName.</summary>
    private static ModSettingViewModel NamedVm(string displayName)
    {
        ModSettingViewModel vm = Reflect.Uninitialized<ModSettingViewModel>();
        Reflect.SetField(vm, "<DisplayName>k__BackingField", displayName);
        return vm;
    }

    [Fact]
    public void IsPrimaryFolderPath_FolderNameMatchesDisplayName_IsTrue()
    {
        NamedVm("Bijin AIO").IsPrimaryFolderPath(@"C:\Mods\Bijin AIO").Should().BeTrue();
    }

    [Fact]
    public void IsPrimaryFolderPath_IgnoresCaseAndTrailingSeparator()
    {
        // Paths arrive from folder enumeration, dialogs and persisted settings, which agree on
        // neither casing nor trailing separators.
        ModSettingViewModel vm = NamedVm("Bijin AIO");
        vm.IsPrimaryFolderPath(@"C:\Mods\BIJIN AIO\").Should().BeTrue();
        vm.IsPrimaryFolderPath(@"C:\Mods\bijin aio/").Should().BeTrue();
    }

    [Fact]
    public void IsPrimaryFolderPath_DifferentFolderName_IsFalse()
    {
        // The silent-dependency case locking exists for: same mod, different folder.
        NamedVm("Bijin AIO").IsPrimaryFolderPath(@"C:\Mods\Bijin Textures").Should().BeFalse();
    }

    [Fact]
    public void IsPrimaryFolderPath_MatchIsOnTheLeafOnly_NotAnAncestor()
    {
        NamedVm("Bijin AIO").IsPrimaryFolderPath(@"C:\Mods\Bijin AIO\Textures").Should().BeFalse();
    }

    [Fact]
    public void IsPrimaryFolderPath_BlankPath_IsFalse()
    {
        ModSettingViewModel vm = NamedVm("Bijin AIO");
        vm.IsPrimaryFolderPath(null).Should().BeFalse();
        vm.IsPrimaryFolderPath("   ").Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // RemoveFolderPath — backstop behind the hidden X on the primary row
    // ------------------------------------------------------------------

    /// <summary>Builds a ModSettingViewModel without its heavy ctor, seeding DisplayName and the folder
    /// list that RemoveFolderPath mutates.</summary>
    private static ModSettingViewModel NamedVm(string displayName, params string[] folderPaths)
    {
        ModSettingViewModel vm = NamedVm(displayName);
        Reflect.SetField(vm, "<CorrespondingFolderPaths>k__BackingField",
            new ObservableCollection<string>(folderPaths));
        return vm;
    }

    [Fact]
    public void RemoveFolderPath_PrimaryFolder_IsRefused()
    {
        // Dropping the anchor folder is circular — the Refresh it triggers strips the entry back
        // and the next mods-folder scan rebuilds it from the very same folder. The guard also
        // returns before the command/parent-VM fields an uninitialized VM doesn't have, which is
        // what makes this reachable here at all.
        ModSettingViewModel vm = NamedVm("Bijin AIO", @"C:\Mods\Bijin AIO", @"C:\Mods\Bijin Textures");

        Reflect.InvokeVoid(vm, "RemoveFolderPath", @"C:\Mods\Bijin AIO");

        vm.CorrespondingFolderPaths.Should().Equal(@"C:\Mods\Bijin AIO", @"C:\Mods\Bijin Textures");
    }

    [Fact]
    public void RemoveFolderPath_PrimaryFolder_IsRefused_RegardlessOfCasingOrTrailingSeparator()
    {
        ModSettingViewModel vm = NamedVm("Bijin AIO", @"C:\Mods\Bijin AIO");

        Reflect.InvokeVoid(vm, "RemoveFolderPath", @"C:\Mods\BIJIN AIO\");

        vm.CorrespondingFolderPaths.Should().ContainSingle().Which.Should().Be(@"C:\Mods\Bijin AIO");
    }
}
