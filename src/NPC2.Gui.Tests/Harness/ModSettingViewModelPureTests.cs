using System.Collections.ObjectModel;
using FluentAssertions;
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
    private static readonly string[] Strings1 = new[] { "/Mods/Apachii Hair", "/Games/Skyrim/SG Brows" };
    private static readonly string[] Strings2 = new[] { "Apachii Hair", "SG Brows" };
    private static readonly string[] Strings3 = new[] { "", "   ", "/", "//" };
    private static readonly string[] Strings5 = new[] { "/Mods/KS Hair/" };
    private static readonly string[] Strings6 = new[]
    {
        "/Mods/Hair",
        "   ",
        "",
        "/Other/hair"
    };
    private static readonly string[] Strings4 = new[] { "", "/Mods/Real" };

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static HashSet<string> SafeFolderNames(IEnumerable<string>? paths) =>
        // Wrap the single argument in an explicit object[] so a null `paths` is passed as a
        // one-element args array (a null element), not as a null args array.
        Reflect.InvokeStatic<ModSettingViewModel, HashSet<string>>("SafeFolderNames", new object?[] { paths }) ?? throw new InvalidOperationException("SafeFolderNames returned null.");

    private static bool HasAnyAssignedPath(IReadOnlyCollection<string>? paths) =>
        // Explicit args array so a null `paths` is the single argument, not a null args array.
        Reflect.InvokeStatic<ModSettingViewModel, bool>("HasAnyAssignedPath", new object?[] { paths });

    // ------------------------------------------------------------------
    // SafeFolderNames — private static helper
    // ------------------------------------------------------------------

    [Fact]
    public void SafeFolderNamesReturnsLeafFolderNames()
    {
        HashSet<string> names = SafeFolderNames(Strings1);

        names.Should().BeEquivalentTo(Strings2);
    }

    [Fact]
    public void SafeFolderNamesTrimsTrailingSeparators()
    {
        HashSet<string> names = SafeFolderNames(Strings5);
        names.Should().ContainSingle().Which.Should().Be("KS Hair");
    }

    [Fact]
    public void SafeFolderNamesIgnoresBlankEntriesAndIsCaseInsensitiveSet()
    {
        HashSet<string> names = SafeFolderNames(Strings6);

        names.Should().ContainSingle().Which.Should().BeEquivalentTo("Hair");
    }

    [Fact]
    public void SafeFolderNamesNullInputReturnsEmptySet()
    {
        SafeFolderNames(null).Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // HasAnyAssignedPath — private static helper
    // ------------------------------------------------------------------

    [Fact]
    public void HasAnyAssignedPathNullCollectionIsFalse()
    {
        HasAnyAssignedPath(null).Should().BeFalse();
    }

    [Fact]
    public void HasAnyAssignedPathEmptyCollectionIsFalse()
    {
        HasAnyAssignedPath(Array.Empty<string>()).Should().BeFalse();
    }

    [Fact]
    public void HasAnyAssignedPathOnlyBlankAndSeparatorOnlyPathsIsFalse()
    {
        // Each entry trims to empty after stripping directory separators / whitespace.
        HasAnyAssignedPath(Strings3).Should().BeFalse();
    }

    [Fact]
    public void HasAnyAssignedPathAnyRealPathIsTrue()
    {
        HasAnyAssignedPath(Strings4).Should().BeTrue();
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
    public void IsPrimaryFolderPathFolderNameMatchesDisplayNameIsTrue()
    {
        NamedVm("Bijin AIO").IsPrimaryFolderPath("/Mods/Bijin AIO").Should().BeTrue();
    }

    [Fact]
    public void IsPrimaryFolderPathIgnoresCaseAndTrailingSeparator()
    {
        // Paths arrive from folder enumeration, dialogs and persisted settings, which agree on
        // neither casing nor trailing separators.
        ModSettingViewModel vm = NamedVm("Bijin AIO");
        vm.IsPrimaryFolderPath("/Mods/BIJIN AIO/").Should().BeTrue();
        vm.IsPrimaryFolderPath("/Mods/bijin aio/").Should().BeTrue();
    }

    [Fact]
    public void IsPrimaryFolderPathDifferentFolderNameIsFalse()
    {
        // The silent-dependency case locking exists for: same mod, different folder.
        NamedVm("Bijin AIO").IsPrimaryFolderPath("/Mods/Bijin Textures").Should().BeFalse();
    }

    [Fact]
    public void IsPrimaryFolderPathMatchIsOnTheLeafOnlyNotAnAncestor()
    {
        NamedVm("Bijin AIO").IsPrimaryFolderPath("/Mods/Bijin AIO/Textures").Should().BeFalse();
    }

    [Fact]
    public void IsPrimaryFolderPathBlankPathIsFalse()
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
    public void RemoveFolderPathPrimaryFolderIsRefused()
    {
        // Dropping the anchor folder is circular — the Refresh it triggers strips the entry back
        // and the next mods-folder scan rebuilds it from the very same folder. The guard also
        // returns before the command/parent-VM fields an uninitialized VM doesn't have, which is
        // what makes this reachable here at all.
        ModSettingViewModel vm = NamedVm("Bijin AIO", "/Mods/Bijin AIO", "/Mods/Bijin Textures");

        Reflect.InvokeVoid(vm, "RemoveFolderPath", "/Mods/Bijin AIO");

        vm.CorrespondingFolderPaths.Should().Equal("/Mods/Bijin AIO", "/Mods/Bijin Textures");
    }

    [Fact]
    public void RemoveFolderPathPrimaryFolderIsRefusedRegardlessOfCasingOrTrailingSeparator()
    {
        ModSettingViewModel vm = NamedVm("Bijin AIO", "/Mods/Bijin AIO");

        Reflect.InvokeVoid(vm, "RemoveFolderPath", "/Mods/BIJIN AIO/");

        vm.CorrespondingFolderPaths.Should().ContainSingle().Which.Should().Be("/Mods/Bijin AIO");
    }
}
