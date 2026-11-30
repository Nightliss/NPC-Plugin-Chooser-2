using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services.CharacterViewerHost.Adapters;
using NPC2.Core.Services.ModIssues;
using SkyRender;
using SkyRender.Character;
using SkyRender.Character.Offscreen;
using SkyRender.Offscreen;

namespace NPC2.Core.Services.Mugshots;

/// <summary>Renders one NPC's mugshot for one mod through the offscreen renderer; the host-free core of the WPF app's InternalMugshotGenerator, without its FaceGen-vs-records dark-face check.</summary>
public sealed class MugshotGenerator(
    NpcMeshResolver resolver,
    IOffscreenRenderer renderer,
    Settings settings,
    ICharacterViewerSettings viewerSettings,
    NpcChooserBsaProviderAdapter bsa)
{
    public async Task<MugshotResult> RenderAsync(FormKey npc, ModSetting mod, string outputPath, CancellationToken token)
    {
        if (!DiskSpaceGuard.CheckRenderPreflight(outputPath))
        {
            return new MugshotResult(MugshotOutcome.DiskFull, null, ["Too little free disk space for the render cache or the output drive."], [], []);
        }

        ResolvedNpcMeshPaths? paths = resolver.Resolve(npc, mod);
        if (paths == null)
        {
            return MugshotResult.NotRendered($"{npc}: mesh paths did not resolve for '{mod.DisplayName}'.");
        }

        await Task.Run(() =>
        {
            bsa.EnsureAllArchivesOpened();
            bsa.EnsureArchivesForMod(mod);
        }, token);

        if (!resolver.FaceGenExists(npc, mod))
        {
            return MugshotResult.NotRendered($"{npc}: '{mod.DisplayName}' has no FaceGen for this NPC.");
        }

        (bool outfit, bool headgear) = settings.GetEffectiveAttireFlags(npc);
        IReadOnlyList<MeshOverride> overrides = resolver.ResolveAttireMeshOverrides(npc, mod, outfit, headgear,
            null, out _, alwaysRenderOutfitWigsAndAntlers: true);
        var missingMeshes = new List<string>();
        var missingTextures = new List<string>();
        var missingOutfitTextures = new List<string>();
        var overrideWarnings = new List<MeshOverrideWarning>();
        InternalMugshotSettings cfg = settings.InternalMugshot;
        var request = new NpcRenderRequest
        {
            MeshPaths = paths,
            MeshOverrides = overrides.Count > 0 ? overrides : null,
            MeshOverrideWarningDetailsOut = overrideWarnings,
            MissingOutfitTexturePathsOut = missingOutfitTextures,
            Width = cfg.OutputWidth,
            Height = cfg.OutputHeight,
            BackgroundRgb = (cfg.BackgroundR, cfg.BackgroundG, cfg.BackgroundB),
            Lighting = Layout(cfg.LightingLayoutName),
            Colors = Colors(cfg.LightingColorSchemeName),
            Camera = cfg.CameraMode == InternalMugshotCameraMode.Manual ? ManualCamera(cfg) : AutoCamera(cfg),
            EnableNormalMapHack = settings.EnableNormalMapHack,
            UseModdedFallbackTextures = settings.UseModdedFallbackTextures,
            AdditionalScopes = resolver.BuildResolutionScopes(mod, npc),
            AllowLoadOrderFallback = true,
            Cancellation = token,
            MissingMeshPathsOut = missingMeshes,
            MissingTexturePathsOut = missingTextures,
            VanillaLooseOverridesBsa = cfg.VanillaLooseOverridesBsa,
            VanillaLooseOverridesModLoose = cfg.VanillaLooseOverridesModLoose,
            RenderMissingTextureAsWireframe = cfg.RenderMissingTextureAsWireframe,
            EnableToneMapping = cfg.EnableToneMapping,
            EnableShadows = cfg.EnableShadows,
            ExcludeHairShadowCaster = cfg.ExcludeHairShadowCaster,
            SoftenShadowEdges = cfg.SoftenShadowEdges,
            ShadowPcfRadius = cfg.ShadowPcfRadius,
            TightShadowFrustum = cfg.TightShadowFrustum,
            ShadowFrustumRadius = cfg.ShadowFrustumRadius,
            EnableAmbientOcclusion = cfg.EnableAmbientOcclusion,
            SsaoRadius = cfg.SsaoRadius,
            SsaoBias = cfg.SsaoBias,
            SsaoIntensity = cfg.SsaoIntensity,
            SsaoThickness = cfg.SsaoThickness,
            SsaoHairGap = cfg.SsaoHairGap,
            EnableEyeCatchlight = cfg.EnableEyeCatchlight,
            SubsurfaceStrength = cfg.SubsurfaceStrength,
            VignetteRadius = cfg.VignetteRadius,
            VignetteIntensity = cfg.VignetteIntensity,
            SkinSaturationBoost = cfg.SkinSaturationBoost,
            Exposure = cfg.Exposure,
            TonemapHairRelief = cfg.TonemapHairRelief,
            HairAlbedoCompensate = cfg.HairAlbedoCompensate,
            DaylightBoost = cfg.DaylightBoost,
            DaylightBoostIntensity = cfg.DaylightBoostIntensity,
            EnableBloom = cfg.EnableBloom,
            BloomIntensity = cfg.BloomIntensity,
        };

        long diskFullBefore = DiskSpaceGuard.DiskFullEventCount;
        await renderer.PrewarmAsync(request);
        byte[] png = await renderer.RenderToPngAsync(request);
        if (DiskSpaceGuard.DiskFullEventCount != diskFullBefore)
        {
            return new MugshotResult(MugshotOutcome.DiskFull, null, ["An asset failed to extract for lack of disk space; the render would be partial."], missingMeshes, missingTextures);
        }

        // StalePhysicsConfig is the mod's own broken physics link: the image is right, so it is not reported.
        var warnings = overrideWarnings.Where(w => w.Kind != MeshOverrideWarningKind.StalePhysicsConfig).Select(w => w.Message)
            .Concat(missingOutfitTextures.Select(t => $"missing outfit texture {t}")).ToList();
        return MugshotResult.FromRender(png, warnings, missingMeshes, missingTextures);
    }

    private LightingLayout Layout(string? name) => string.IsNullOrWhiteSpace(name)
        ? LightingPresets.DefaultLayout
        : LightingPresets.FindLayoutOrDefault(name, viewerSettings.UserLightingLayouts);

    private LightingColorScheme Colors(string? name) => string.IsNullOrWhiteSpace(name)
        ? LightingPresets.DefaultColorScheme
        : LightingPresets.FindColorSchemeOrDefault(name, viewerSettings.UserLightingColorSchemes);

    private static CameraFraming.MeshAware AutoCamera(InternalMugshotSettings cfg)
    {
        var shapes = new List<FramingShape> { new() { Selector = FramingShapeSelector.PrimaryHead.Instance } };
        if (cfg.IncludeAccessories)
        {
            shapes.Add(new FramingShape
            {
                Selector = FramingShapeSelector.HeadAccessories.Instance,
                Filter = FramingShapeFilter.AboveLowerYOfPrimaryHead.Instance,
                Padding = cfg.HairAbovePadding,
            });
        }

        return new CameraFraming.MeshAware(shapes, FrameTopFraction: cfg.HeadTopFraction,
            FrameBottomFraction: cfg.HeadBottomFraction, Yaw: cfg.Yaw, Pitch: cfg.Pitch);
    }

    private static CameraFraming.OrbitState ManualCamera(InternalMugshotSettings cfg) =>
        new CameraFraming.OrbitState(cfg.ManualDistance, cfg.ManualAzimuth, cfg.ManualElevation,
            cfg.ManualTargetX, cfg.ManualTargetY, cfg.ManualTargetZ);
}
