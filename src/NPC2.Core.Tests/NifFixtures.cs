using FluentAssertions;
using NiflySharp;
using NiflySharp.Bitfields;
using NiflySharp.Blocks;
using NiflySharp.Enums;
using NiflySharp.Structs;
using NPC2.Core.Services;
using SkyRender;

namespace NPC2.Core.Tests;

internal static class NifFixtures
{
    internal sealed record ShapeSpec(string Name, string[]? Textures = null, float Alpha = 1f, ushort? AlphaFlags = null, (float R, float G, float B)? HairTint = null, bool Shaderless = false);

    internal static string BuildNif(TempDir tmp, string fileName, params (string Name, string Value)[] extraData)
    {
        string path = tmp.Combine(fileName);
        WriteNif(path, extraData);
        return path;
    }

    internal static void WriteNif(string path, params (string Name, string Value)[] extraData)
    {
        var nif = new NifFile(NiVersion.GetSSE());
        var root = new BSFadeNode { Name = new NiStringRef("Scene Root") };
        nif.AddBlock(root);
        root.ExtraDataList = new NiBlockRefArray<NiExtraData>();
        foreach ((string name, string value) in extraData)
        {
            int id = nif.AddBlock(new NiStringExtraData { Name = new NiStringRef(name), StringData = new NiStringRef(value) });
            root.ExtraDataList.AddBlockRef(id);
        }

        nif.Save(path).Should().Be(0, "the fixture NIF should save cleanly");
    }

    internal static Dictionary<string, string> BuildRenames(string prefix, params string[] shapeNames) =>
        shapeNames.ToDictionary(n => n, n => prefix + n, StringComparer.OrdinalIgnoreCase);

    internal static string BuildShapesNif(TempDir tmp, string fileName, params ShapeSpec[] shapes) =>
        Build(tmp, fileName, skinNodeName: null, rootExtraData: [], shapes);

    internal static string BuildFaceGenNif(TempDir tmp, string fileName, params ShapeSpec[] shapes) =>
        Build(tmp, fileName, NifHandler.FaceGenSkinNodeName, [], shapes);

    internal static string BuildShapesNif(TempDir tmp, string fileName, (string Name, string Value)[] rootExtraData, params ShapeSpec[] shapes) =>
        Build(tmp, fileName, skinNodeName: null, rootExtraData, shapes);

    private static string Build(TempDir tmp, string fileName, string? skinNodeName, (string Name, string Value)[] rootExtraData, ShapeSpec[] shapes)
    {
        string path = tmp.Combine(fileName);
        var nif = new NifFile(NiVersion.GetSSE());
        var root = new BSFadeNode { Name = new NiStringRef("Scene Root") };
        nif.AddBlock(root);
        root.Children = new NiBlockRefArray<NiAVObject>();
        root.ExtraDataList = new NiBlockRefArray<NiExtraData>();
        foreach ((string name, string value) in rootExtraData)
        {
            root.ExtraDataList.AddBlockRef(nif.AddBlock(new NiStringExtraData { Name = new NiStringRef(name), StringData = new NiStringRef(value) }));
        }

        NiNode parent = root;
        if (skinNodeName != null)
        {
            parent = new NiNode { Name = new NiStringRef(skinNodeName), Children = new NiBlockRefArray<NiAVObject>() };
            root.Children.AddBlockRef(nif.AddBlock(parent));
        }

        foreach (ShapeSpec spec in shapes)
        {
            var shape = new BSTriShape { Name = new NiStringRef(spec.Name) };
            var shader = new BSLightingShaderProperty { Alpha = spec.Alpha };
            shape.ShaderPropertyRef = new NiBlockRef<BSShaderProperty>();
            if (spec.HairTint is { } tint)
            {
                shader.ShaderType_SK_FO4 = BSLightingShaderType.HairTint;
                shader.HairTintColor = new Color3(tint.R, tint.G, tint.B);
            }

            if (spec.Textures is { } textures)
            {
                var set = new BSShaderTextureSet { NumTextures = 9, Textures = [] };
                for (int i = 0; i < 9; i++)
                {
                    set.Textures.Add(new NiString4(i < textures.Length ? textures[i] : string.Empty));
                }

                shader.TextureSetRef = new NiBlockRef<BSShaderTextureSet>(nif.AddBlock(set));
            }

            if (!spec.Shaderless)
            {
                shape.ShaderPropertyRef = new NiBlockRef<BSShaderProperty>(nif.AddBlock(shader));
            }
            if (spec.AlphaFlags is { } flags)
            {
                shape.AlphaPropertyRef = new NiBlockRef<NiAlphaProperty>(nif.AddBlock(new NiAlphaProperty { Flags = new AlphaFlags(flags) }));
            }

            parent.Children.AddBlockRef(nif.AddBlock(shape));
        }

        nif.Save(path).Should().Be(0, "the fixture NIF should save cleanly");
        return path;
    }

    internal static readonly (float R, float G, float B) FaceGenHairTint = (0.5176f, 0.4157f, 0.3529f);
    internal static readonly (float R, float G, float B) PlaceholderTint = (0.1333f, 0.1333f, 0.1333f);
    internal static readonly (float R, float G, float B) NeutralTint = (1f, 1f, 1f);
    internal static readonly (float R, float G, float B) RecordHairColor = (0.75f, 0.25f, 0.10f);

    internal static bool Approximately((float R, float G, float B) a, (float R, float G, float B) b) =>
        Math.Abs(a.R - b.R) < 0.002f && Math.Abs(a.G - b.G) < 0.002f && Math.Abs(a.B - b.B) < 0.002f;

    internal static List<(float R, float G, float B)> ReadHairTints(string path, Func<string, bool> nameFilter)
    {
        var nif = new NifFile();
        nif.Load(path).Should().Be(0);
        return nif.GetShapes()
            .Where(s => !string.IsNullOrEmpty(s.Name?.String) && nameFilter(s.Name!.String))
            .Select(s => nif.GetBlock<BSLightingShaderProperty>(s.ShaderPropertyRef))
            .Where(p => p is { ShaderType_SK_FO4: BSLightingShaderType.HairTint })
            .Select(p => (p!.HairTintColor.R, p.HairTintColor.G, p.HairTintColor.B))
            .ToList();
    }

    internal sealed class NullRenderLogger : IRenderLogger
    {
        public void LogMessage(string message) { }
        public void LogError(string message) { }
        public void LogError(string message, Exception ex) { }
    }
}
