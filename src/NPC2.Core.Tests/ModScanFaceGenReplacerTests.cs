using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

[Collection("CaseInsensitivePath")]
public class ModScanFaceGenReplacerTests
{
    private static readonly FormKey Npc = FormKey.Factory("000800:Source.esp");
    private static readonly IReadOnlyDictionary<string, HashSet<FormKey>> NoEditorIds = new Dictionary<string, HashSet<FormKey>>();

    private static (string Mesh, string Tex) FaceGenRelPaths(FormKey fk)
    {
        (string? meshSub, string? texSub) = Auxilliary.GetFaceGenSubPathStrings(fk);
        string mesh = Path.Combine("Meshes", meshSub).Replace('\\', '/').ToLowerInvariant();
        string tex = Path.Combine("Textures", texSub).Replace('\\', '/').ToLowerInvariant();
        return (mesh, tex);
    }

    private static bool Exists(IEnumerable<string> folders, FormKey fk, Dictionary<string, HashSet<string>> loose, HashSet<string> bsa) =>
        ModScanService.FaceGenExists(folders, fk, loose, bsa);

    [Fact]
    public void FaceGenExistsLooseMeshHitReturnsTrue()
    {
        using var dir = new TempDir(nameof(FaceGenExistsLooseMeshHitReturnsTrue));
        (string mesh, string _) = FaceGenRelPaths(Npc);
        var loose = new Dictionary<string, HashSet<string>> { [dir.Path] = new() { mesh } };

        Exists([dir.Path], Npc, loose, new HashSet<string>()).Should().BeTrue();
    }

    [Fact]
    public void FaceGenExistsLooseTintHitReturnsTrue()
    {
        using var dir = new TempDir(nameof(FaceGenExistsLooseTintHitReturnsTrue));
        (string _, string tex) = FaceGenRelPaths(Npc);
        var loose = new Dictionary<string, HashSet<string>> { [dir.Path] = new() { tex } };

        Exists([dir.Path], Npc, loose, new HashSet<string>()).Should().BeTrue();
    }

    [Fact]
    public void FaceGenExistsLooseLookupIsCaseInsensitive()
    {
        using var dir = new TempDir(nameof(FaceGenExistsLooseLookupIsCaseInsensitive));
        (string mesh, string _) = FaceGenRelPaths(Npc);
        var loose = new Dictionary<string, HashSet<string>> { [dir.Path] = new() { mesh.ToUpperInvariant() } };

        Exists([dir.Path], Npc, loose, new HashSet<string>()).Should().BeTrue();
    }

    [Fact]
    public void FaceGenExistsLooseCacheKeyedToDifferentFolderIsMiss()
    {
        using var dir = new TempDir(nameof(FaceGenExistsLooseCacheKeyedToDifferentFolderIsMiss));
        (string mesh, string tex) = FaceGenRelPaths(Npc);
        var loose = new Dictionary<string, HashSet<string>> { [Path.Combine(dir.Path, "other")] = new() { mesh, tex } };

        Exists([dir.Path], Npc, loose, new HashSet<string>()).Should().BeFalse();
    }

    [Fact]
    public void FaceGenExistsNoFoldersSkipsLooseBranch()
    {
        (string mesh, string tex) = FaceGenRelPaths(Npc);
        var loose = new Dictionary<string, HashSet<string>> { ["irrelevant"] = new() { mesh, tex } };

        Exists([], Npc, loose, new HashSet<string>()).Should().BeFalse();
    }

    [Fact]
    public void FaceGenExistsBsaMeshHitReturnsTrue()
    {
        (string mesh, string _) = FaceGenRelPaths(Npc);

        Exists([], Npc, new Dictionary<string, HashSet<string>>(), new HashSet<string> { mesh }).Should().BeTrue();
    }

    [Fact]
    public void FaceGenExistsBsaTintHitReturnsTrue()
    {
        (string _, string tex) = FaceGenRelPaths(Npc);

        Exists([], Npc, new Dictionary<string, HashSet<string>>(), new HashSet<string> { tex }).Should().BeTrue();
    }

    [Fact]
    public void FaceGenExistsBsaCacheIsCaseSensitiveHashSetDefaultComparer()
    {
        (string mesh, string _) = FaceGenRelPaths(Npc);

        Exists([], Npc, new Dictionary<string, HashSet<string>>(), new HashSet<string> { mesh.ToUpperInvariant() })
            .Should().BeFalse();
    }

    [Fact]
    public void FaceGenExistsNeitherCacheHasItReturnsFalse()
    {
        var loose = new Dictionary<string, HashSet<string>> { ["anyFolder"] = new() { "unrelated/path.nif" } };

        Exists(["anyFolder"], Npc, loose, new HashSet<string> { "another/unrelated.dds" }).Should().BeFalse();
    }

    [Fact]
    public void FaceGenExistsPathFormatLocksLowercaseForwardSlashWithTypePrefix()
    {
        var fk = FormKey.Factory("01A696:Skyrim.esm");
        (string mesh, string tex) = FaceGenRelPaths(fk);

        mesh.Should().Be("meshes/actors/character/facegendata/facegeom/skyrim.esm/0001a696.nif");
        tex.Should().Be("textures/actors/character/facegendata/facetint/skyrim.esm/0001a696.dds");
        Exists([], fk, new Dictionary<string, HashSet<string>>(), new HashSet<string> { mesh }).Should().BeTrue();
    }

    [Fact]
    public void FaceGenExistsDistinctFormKeysDoNotCollide()
    {
        var absent = FormKey.Factory("000801:Source.esp");
        (string presentMesh, string _) = FaceGenRelPaths(Npc);
        var bsa = new HashSet<string> { presentMesh };

        Exists([], Npc, new Dictionary<string, HashSet<string>>(), bsa).Should().BeTrue();
        Exists([], absent, new Dictionary<string, HashSet<string>>(), bsa)
            .Should().BeFalse("a different local form ID maps to a different facegen filename");
    }

    private static ModScanEntry ReplacerEntry(string folder, Dictionary<FormKey, string>? names = null)
    {
        var setting = new ModSetting
        {
            DisplayName = "Replacer Pack",
            CorrespondingFolderPaths = new List<string> { folder },
        };
        foreach ((FormKey key, string name) in names ?? new Dictionary<FormKey, string>())
        {
            setting.NpcFormKeysToDisplayName[key] = name;
        }

        return new ModScanEntry(setting);
    }

    private static void WriteRecastPatch(TempDir tmp, string body) =>
        File.WriteAllText(tmp.Combine("SKSE", "Plugins", "Recast", "Patches", "Pack", "pack.toml"),
            "[manifest]\nname = \"Pack\"\npriority = 100\napi_version = 1\n" + body);

    [Fact]
    public async Task ImportsRecastFacesBecomeGuestPairsEditorIdsThroughTheirOwnMaps()
    {
        using var tmp = new TempDir("recastimport");
        var lydia = FormKey.Factory("0A2C8E:Skyrim.esm");
        var mjoll = FormKey.Factory("01327E:Skyrim.esm");
        var donorA = FormKey.Factory("000801:Pack.esp");
        var donorB = FormKey.Factory("000802:Pack.esp");
        WriteRecastPatch(tmp,
            "[[npcs]]\ntarget = \"0x000A2C8E~Skyrim.esm\"\nface = \"0x801~Pack.esp\"\n" +
            "[replacements]\nMjoll = \"Pack_Mjoll\"\n" +
            "[[recasts]]\ntarget = { editor_id = \"Unknown\" }\nsource = { form_id = \"0x803~Pack.esp\" }\n");
        var envMap = new Dictionary<string, HashSet<FormKey>> { ["Mjoll"] = new() { mjoll } };
        var modMap = new Dictionary<string, HashSet<FormKey>> { ["Pack_Mjoll"] = new() { donorB } };
        ModScanEntry entry = ReplacerEntry(tmp.Path, new Dictionary<FormKey, string> { [donorA] = "Lydia (Pack)" });

        List<(FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName)> guests =
            await ModScanService.GetReplacerImportsAsync(entry, envMap, modMap);

        guests.Should().BeEquivalentTo(new[]
        {
            (lydia, donorA, "Replacer Pack", "Lydia (Pack)"),
            (mjoll, donorB, "Replacer Pack", "No Name"),
        }, "an EditorID target the load order does not know yields no pair");
    }

    [Fact]
    public async Task ImportsSkyPatcherAndRecastInOneModAreBothRead()
    {
        using var tmp = new TempDir("recastimport");
        File.WriteAllLines(tmp.Combine("SKSE", "Plugins", "SkyPatcher", "npc", "pack.ini"),
            ["filterByNpcs=Skyrim.esm|13BBF:copyVisualStyle=Pack.esp|800"]);
        WriteRecastPatch(tmp, "[[npcs]]\ntarget = \"0x000A2C8E~Skyrim.esm\"\nface = \"0x801~Pack.esp\"\n");

        List<(FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName)> guests =
            await ModScanService.GetReplacerImportsAsync(ReplacerEntry(tmp.Path), NoEditorIds, NoEditorIds);

        guests.Select(g => (g.TargetNpc, g.SourceNpc)).Should().BeEquivalentTo(new[]
        {
            (FormKey.Factory("013BBF:Skyrim.esm"), FormKey.Factory("000800:Pack.esp")),
            (FormKey.Factory("0A2C8E:Skyrim.esm"), FormKey.Factory("000801:Pack.esp")),
        });
    }

    [Fact]
    public async Task TargetModKeysIncludeRecastTargetsWithModMapFallback()
    {
        using var tmp = new TempDir("recastimport");
        WriteRecastPatch(tmp,
            "[[npcs]]\ntarget = \"0x00000D62~3DNPC.esp\"\nface = \"0x801~Pack.esp\"\n" +
            "[[npcs]]\ntarget = \"OnDiskOnly\"\nface = \"0x802~Pack.esp\"\n");
        var modMap = new Dictionary<string, HashSet<FormKey>> { ["OnDiskOnly"] = new() { FormKey.Factory("000D63:Foundation.esm") } };

        HashSet<ModKey> keys = await ModScanService.GetReplacerTargetModKeysAsync(ReplacerEntry(tmp.Path), NoEditorIds, modMap);

        keys.Should().BeEquivalentTo(new[] { ModKey.FromFileName("3DNPC.esp"), ModKey.FromFileName("Foundation.esm") });
    }
}
