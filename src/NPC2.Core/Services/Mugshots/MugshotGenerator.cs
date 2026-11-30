using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services.CharacterViewerHost;
using NPC2.Core.Services.CharacterViewerHost.Adapters;
using NPC2.Core.Services.ModIssues;
using NPC2.Core.Services.OutfitDistribution;
using SkyRender;
using SkyRender.Character;
using SkyRender.Character.Offscreen;
using SkyRender.Offscreen;

namespace NPC2.Core.Services.Mugshots;

/// <summary>Renders one NPC's mugshot for one mod through the offscreen renderer; the host-free core of the GUI's InternalMugshotGenerator, without its FaceGen-vs-records dark-face check.</summary>
public sealed class MugshotGenerator(
    NpcMeshResolver resolver,
    IOffscreenRenderer renderer,
    Settings settings,
    ICharacterViewerSettings viewerSettings,
    NpcChooserBsaProviderAdapter bsa)
{
    public async Task<MugshotResult> RenderAsync(FormKey npc, ModSetting mod, string outputPath, CancellationToken token)
    {
        PrepareResult result = await PrepareAsync(npc, mod, outputPath, null, null, token).ConfigureAwait(false);
        if (!result.TryGet(out PreparedMugshot? prepared, out MugshotResult? failure))
        {
            return failure;
        }

        RenderedMugshot rendered = await RenderPreparedAsync(prepared).ConfigureAwait(false);
        if (rendered.Png == null)
        {
            return new MugshotResult(MugshotOutcome.DiskFull, null, ["An asset failed to extract for lack of disk space; the render would be partial."], prepared.MissingMeshes, prepared.MissingTextures);
        }

        // StalePhysicsConfig is the mod's own broken physics link: the image is right, so it is not reported.
        var warnings = prepared.OverrideWarnings.Where(w => w.Kind != MeshOverrideWarningKind.StalePhysicsConfig).Select(w => w.Message)
            .Concat(prepared.MissingOutfitTextures.Select(t => $"missing outfit texture {t}")).ToList();
        return MugshotResult.FromRender(rendered.Png, warnings, prepared.MissingMeshes, prepared.MissingTextures);
    }

    /// <summary>Resolves the NPC and builds the render request; A null <paramref name="outputPath"/> skips the disk-space preflight (cache warm-up renders nothing).</summary>
    public async Task<PrepareResult> PrepareAsync(
        FormKey npc, ModSetting? mod, string? outputPath, FormKey? targetNpc, MugshotRequestHooks? hooks, CancellationToken token)
    {
        if (outputPath != null && !DiskSpaceGuard.CheckRenderPreflight(outputPath))
        {
            return PrepareResult.Fail(new MugshotResult(MugshotOutcome.DiskFull, null, ["Too little free disk space for the render cache or the output drive."], [], []));
        }

        ResolvedNpcMeshPaths? paths = resolver.Resolve(npc, mod);
        if (paths == null)
        {
            return PrepareResult.Fail(MugshotResult.NotRendered($"{npc}: mesh paths did not resolve for '{mod?.DisplayName}'."));
        }

        await Task.Run(() =>
        {
            bsa.EnsureAllArchivesOpened();
            bsa.EnsureArchivesForMod(mod);
        }, token).ConfigureAwait(false);

        if (!resolver.FaceGenExists(npc, mod))
        {
            return PrepareResult.Fail(MugshotResult.NotRendered($"{npc}: '{mod?.DisplayName}' has no FaceGen for this NPC."));
        }

        (bool outfit, bool headgear) = settings.GetEffectiveAttireFlags(npc);
        IReadOnlyList<MeshOverride> overrides = resolver.ResolveAttireMeshOverrides(npc, mod, outfit, headgear,
            targetNpc, out OutfitDisplayResult outfitDisplay, alwaysRenderOutfitWigsAndAntlers: true);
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
            AllowLoadOrderFallback = !RenderResolutionMode.ForceLegacy,
            Cancellation = token,
            MissingMeshPathsOut = missingMeshes,
            MissingTexturePathsOut = missingTextures,
            DataFolderFallbackPathsOut = hooks?.DataFolderFallbackPaths,
            PrewarmFallbackPathsOut = hooks?.PrewarmFallbackPaths,
            DiagnosticLog = hooks?.DiagnosticLog,
            TimingsOut = hooks?.Timings,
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

        return PrepareResult.Success(new PreparedMugshot(paths, request, missingMeshes, missingTextures, missingOutfitTextures, overrideWarnings,
            outfitDisplay, outfit, headgear));
    }

    /// <summary>Warms the renderer's caches, then renders. A null <see cref="RenderedMugshot.Png"/> means an asset failed to extract for lack of disk space and the image would be partial.</summary>
    public async Task<RenderedMugshot> RenderPreparedAsync(PreparedMugshot prepared)
    {
        long diskFullBefore = DiskSpaceGuard.DiskFullEventCount;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await renderer.PrewarmAsync(prepared.Request).ConfigureAwait(false);
        long prewarmMs = sw.ElapsedMilliseconds;
        byte[] png = await renderer.RenderToPngAsync(prepared.Request).ConfigureAwait(false);
        long renderMs = sw.ElapsedMilliseconds - prewarmMs;
        return new RenderedMugshot(DiskSpaceGuard.DiskFullEventCount != diskFullBefore ? null : png, prewarmMs, renderMs);
    }

    /// <summary>Warms the renderer's caches without rendering.</summary>
    public Task PrewarmAsync(PreparedMugshot prepared) => renderer.PrewarmAsync(prepared.Request);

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
