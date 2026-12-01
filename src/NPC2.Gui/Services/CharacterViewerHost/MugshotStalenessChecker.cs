using System.Diagnostics;
using Mutagen.Bethesda.Plugins;
using Newtonsoft.Json.Linq;
using NPC2.Core.Models;
using NPC2.Core.Services;
using SkyRender;

namespace NPC2.Gui.Services.CharacterViewerHost;

/// <summary>
/// Renderer-stamp-aware staleness check for mugshots. A PNG without the
/// <c>renderer</c> stamp is stale; otherwise <see cref="SkyRenderInfo.Version"/> and
/// a hash of the relevant <see cref="InternalMugshotSettings"/> gate regeneration.
/// PNGs without a "Parameters" tEXt chunk are hand-crafted and left alone.
/// </summary>
public sealed class MugshotStalenessChecker
{
    private readonly Settings _settings;

    /// <summary>Mugshot paths already granted their once-per-SESSION missing-asset
    /// auto-re-render. The missing-asset staleness gates exist so a new session can
    /// pick up files the user installed since the PNG was stamped — but within one
    /// session the files cannot have appeared on their own, and the Mod Issues tab
    /// rebuilds its tile set on every filter tweak, so an unlatched gate re-rendered
    /// every stamped tile per tweak (user-reported 2026-08-21; data-folder-only
    /// stamps were unaffected — that key is staleness-neutral by design). One claim
    /// covers both the NPC and outfit arrays: a single render re-resolves everything
    /// the PNG depicts. Singleton lifetime = session lifetime.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _missingAssetRerenderClaimed =
        new(StringComparer.OrdinalIgnoreCase);

    public MugshotStalenessChecker(Settings settings)
    {
        _settings = settings;
    }

    /// <summary>Forgets the once-per-session missing-asset re-render grants. Called
    /// when the user EXPLICITLY starts a batch generation: unlike the passive tile
    /// loads the claim exists to throttle, an explicit run is the user saying "check
    /// again now" — e.g. after installing the assets a stamp recorded as missing
    /// mid-session.</summary>
    public void ResetMissingAssetRerenderClaims() => _missingAssetRerenderClaimed.Clear();

    /// <summary>Decides whether <paramref name="pngPath"/> needs to be regenerated.</summary>
    /// <param name="pngPath">Path to the existing mugshot PNG.</param>
    /// <param name="npcFormKey">FormKey of the NPC the PNG depicts (used for
    /// the settings-hash check).</param>
    /// <param name="effectiveOutfitIdentityProvider">Lazily supplies the
    /// CURRENT depicted-outfit identity stamp for this tile (see
    /// OutfitDisplayResult.IdentityStamp) — the caller knows the tile's
    /// target/source NPC + mod, which this checker does not. Only invoked for
    /// PNGs stamped with an <c>effective_outfit</c> field (v12+);
    /// null skips the outfit-identity comparison.</param>
    public bool NeedsRegeneration(
        string pngPath,
        FormKey npcFormKey,
        Func<string>? effectiveOutfitIdentityProvider = null)
    {
        var sw = Stopwatch.StartNew();
        int tid = Environment.CurrentManagedThreadId;
        string fileLabel = string.IsNullOrEmpty(pngPath) ? "(empty)" : Path.GetFileName(pngPath);
        Trace($"ENTER tid={tid} npc={npcFormKey} png={fileLabel}");

        // Missing file = always stale (caller should treat as "generate fresh").
        if (string.IsNullOrWhiteSpace(pngPath) || !AppFiles.FileExists(pngPath))
        {
            Trace($"EXIT tid={tid} png={fileLabel} result=STALE(missing) elapsed={sw.ElapsedMilliseconds}ms");
            return true;
        }

        string? json = MugshotPngMetadata.TryRead(pngPath);
        Trace($"  metadata-read tid={tid} png={fileLabel} hasParams={json != null} elapsed={sw.ElapsedMilliseconds}ms");
        if (json == null)
        {
            // No "Parameters" chunk: hand-placed mugshot.
            Trace($"EXIT tid={tid} png={fileLabel} result=FRESH(no-params) elapsed={sw.ElapsedMilliseconds}ms");
            return false;
        }

        if (!HasRendererStamp(json))
        {
            Trace($"EXIT tid={tid} png={fileLabel} result=STALE(no-renderer-stamp) elapsed={sw.ElapsedMilliseconds}ms");
            return true;
        }

        bool result = InternalNeedsRegeneration(pngPath, json, effectiveOutfitIdentityProvider);
        Trace($"EXIT tid={tid} png={fileLabel} result={(result ? "STALE" : "FRESH")} elapsed={sw.ElapsedMilliseconds}ms");
        return result;
    }

    private static void Trace(string message)
    {
        // Both Debug and Trace listeners receive these — Debug captures in
        // VS output for unattached runs; Trace also flows to attached
        // diagnostic listeners (e.g. DebugView) without recompile.
        Debug.WriteLine($"[StalenessChecker] {message}");
        System.Diagnostics.Trace.WriteLine($"[StalenessChecker] {message}");
    }

    private static bool HasRendererStamp(string parametersJson)
    {
        try
        {
            string? renderer = (JToken.Parse(parametersJson) as JObject)?["renderer"]?.Value<string>();
            return string.Equals(renderer, InternalMugshotMetadata.RendererName, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private bool InternalNeedsRegeneration(string pngPath, string parametersJson, Func<string>? effectiveOutfitIdentityProvider)
    {
        JObject? root;
        try
        {
            root = JToken.Parse(parametersJson) as JObject;
        }
        catch (Exception ex)
        {
            Trace($"  Internal: JSON parse failed ({ex.Message}); treating as STALE");
            return true;
        }
        if (root == null)
        {
            Trace("  Internal: JSON root is not an object; treating as STALE");
            return true;
        }

        // Resolution drift — UNGATED. A PNG at the wrong dimensions is a
        // structural mismatch, not a stylistic preference, so it shouldn't
        // share the AutoUpdateStaleMugshots gate with lighting / framing /
        // camera tweaks. (settings_hash also folds in resolution, but that
        // comparison only fires when AutoUpdateStaleMugshots is on; this
        // check ensures even users who've opted out of auto-update
        // regeneration get correctly-sized mugshots.)
        if (root["output_size"] is JArray sizeArr && sizeArr.Count >= 2)
        {
            int? pngW = sizeArr[0].Value<int?>();
            int? pngH = sizeArr[1].Value<int?>();
            int curW = _settings.InternalMugshot.OutputWidth;
            int curH = _settings.InternalMugshot.OutputHeight;
            if (pngW != curW || pngH != curH)
            {
                Trace($"  Internal: resolution drift png={pngW}x{pngH} current={curW}x{curH}");
                return true;
            }
        }

        // Attire drift — UNGATED. The Include Default Outfit / Include headgear
        // toggles change WHAT the mugshot depicts (nude vs. clothed, hair vs.
        // helmet), so a mismatch is a structural content mismatch like
        // resolution, not a stylistic tweak that should share the
        // AutoUpdateStaleMugshots gate. It's also schema-independent: the
        // settings-hash check below is compared at the PNG's stamped schema, so
        // a pre-v9 PNG (no attire fields) would never see the v9 toggle entries
        // and the hash alone could never flag attire drift. A PNG with no attire
        // metadata was rendered before the feature existed → treat as "no
        // attire" (both false), so old mugshots only regenerate once the user
        // actually enables a toggle.
        // Effective attire flags honor a per-NPC "Render" override keyed by the
        // stamped NPC FormKey; fall back to the global toggles when the PNG has
        // no parseable key (older PNGs) or the NPC has no override. Reused below
        // for the settings-hash recompute so both comparisons agree on what the
        // mugshot should depict.
        bool curOutfit, curHeadgear;
        if (FormKey.TryFactory(root["npc_form_key"]?.Value<string>() ?? string.Empty, out FormKey stampedNpcKey))
        {
            (curOutfit, curHeadgear) = _settings.GetEffectiveAttireFlags(stampedNpcKey);
        }
        else
        {
            curOutfit = _settings.InternalMugshot.IncludeDefaultOutfit;
            curHeadgear = _settings.InternalMugshot.IncludeHeadgear;
        }
        bool pngOutfit = root["include_default_outfit"]?.Value<bool?>() ?? false;
        bool pngHeadgear = root["include_headgear"]?.Value<bool?>() ?? false;
        if (pngOutfit != curOutfit || pngHeadgear != curHeadgear)
        {
            Trace($"  Internal: attire drift png(outfit={pngOutfit},headgear={pngHeadgear}) current(outfit={curOutfit},headgear={curHeadgear})");
            return true;
        }

        // Outfit-identity drift — UNGATED for the same reason as the attire
        // toggles: a different depicted outfit is a content mismatch, not a
        // stylistic tweak. Compared by IDENTITY (FormKey string or "none")
        // only: switching patching modes, Include Outfit, or distributor
        // configs re-stales the tile ONLY when the resolved outfit actually
        // changes. PNGs without the stamp predate the feature (pre-v12) and
        // are left alone, matching the attire-toggle migration behavior; the
        // comparison is also skipped when the caller supplies no provider.
        string? stampedOutfitIdentity = root[InternalMugshotMetadata.EffectiveOutfitKey]?.Value<string>();
        string? currentOutfitIdentity = null;
        if (stampedOutfitIdentity != null && effectiveOutfitIdentityProvider != null)
        {
            try
            {
                currentOutfitIdentity = effectiveOutfitIdentityProvider();
            }
            catch (Exception ex)
            {
                Trace($"  Internal: outfit-identity provider threw ({ex.Message}); skipping outfit comparison");
            }
            if (currentOutfitIdentity != null &&
                !string.Equals(stampedOutfitIdentity, currentOutfitIdentity, StringComparison.OrdinalIgnoreCase))
            {
                Trace($"  Internal: outfit-identity drift png='{stampedOutfitIdentity}' current='{currentOutfitIdentity}'");
                return true;
            }
        }

        // Version drift (gated on AutoUpdateOldMugshots).
        if (_settings.AutoUpdateOldMugshots)
        {
            string? pngVersionStr = root["renderer_version"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(pngVersionStr) ||
                !Version.TryParse(pngVersionStr, out Version? pngVersion) ||
                pngVersion < SkyRenderInfo.Version)
            {
                Trace($"  Internal: version drift png='{pngVersionStr}' current={SkyRenderInfo.Version}");
                return true;
            }
        }

        // Missing-asset drift (gated on AutoUpdateMugshotsWithMissingAssets).
        // When the render couldn't resolve some meshes/textures, the stamped
        // arrays record them — the resulting PNG depicts an incomplete model
        // (wireframe shapes / placeholder textures). Treating it as stale
        // gives the user's next session a chance to pick up newly-installed
        // assets automatically. If the assets are still missing on re-render
        // the arrays get re-stamped and we flag stale again next session;
        // user can stop the loop by disabling the toggle or by fixing the
        // load order. Once per SESSION, not per check (see the claim field):
        // tile sets rebuild freely (Mod Issues filter tweaks), and nothing
        // can have installed the files between two checks in one session.
        if (_settings.AutoUpdateMugshotsWithMissingAssets)
        {
            InternalMugshotMetadata.TryReadMissingAssets(
                parametersJson,
                out List<string>? missingMeshes,
                out List<string>? missingTextures);
            if (missingMeshes.Count > 0 || missingTextures.Count > 0)
            {
                if (_missingAssetRerenderClaimed.TryAdd(pngPath, 0))
                {
                    Trace($"  Internal: missing NPC-asset drift meshes={missingMeshes.Count} textures={missingTextures.Count}");
                    return true;
                }
                Trace("  Internal: missing NPC-asset stamp present but its once-per-session re-render was already granted");
            }
        }

        // Missing outfit/headgear assets have their own re-render toggle. Like the
        // NPC arrays they are installable — the render re-stamps and re-flags until
        // the file is present or the toggle is off — and they share the same
        // once-per-session claim (one render re-resolves both). (The stale-physics
        // notices are read by a different key and stay neutral: nothing the user
        // installs can fix a broken mod link.)
        if (_settings.AutoUpdateMugshotsWithMissingOutfitAssets)
        {
            List<string> missingOutfitAssets = InternalMugshotMetadata.TryReadMissingOutfitAssets(parametersJson);
            if (missingOutfitAssets.Count > 0)
            {
                if (_missingAssetRerenderClaimed.TryAdd(pngPath, 0))
                {
                    Trace($"  Internal: missing outfit-asset drift outfit={missingOutfitAssets.Count}");
                    return true;
                }
                Trace("  Internal: missing outfit-asset stamp present but its once-per-session re-render was already granted");
            }
        }

        // Warning-icon visibility drift (ungated — a deliberate user action).
        // A stamp present while its "Show ... Icon" toggle is OFF marks the
        // PNG stale so it re-renders once WITHOUT the stamp (the generator
        // gates stamping on the same toggle), after which this check goes
        // quiet for it. The toggles are intentionally NOT in the settings
        // hash: flipping one refreshes exactly the mugshots that were
        // displaying that icon, not every mugshot. Turning a toggle back ON
        // cannot resurrect icons for PNGs rendered while it was off — the
        // information was never recorded.
        if (!_settings.InternalMugshot.ShowMissingNpcAssetsIcon)
        {
            InternalMugshotMetadata.TryReadMissingAssets(
                parametersJson, out List<string>? stampedMeshes, out List<string>? stampedTextures);
            string? stampedFaceGen = InternalMugshotMetadata.TryReadFaceGenMismatch(parametersJson);
            if (stampedMeshes.Count > 0 || stampedTextures.Count > 0 || stampedFaceGen != null)
            {
                Trace($"  Internal: npc-assets icon disabled but PNG carries stamp (meshes={stampedMeshes.Count} textures={stampedTextures.Count} facegen={stampedFaceGen != null})");
                return true;
            }
        }
        if (!_settings.InternalMugshot.ShowMissingOutfitAssetsIcon &&
            (InternalMugshotMetadata.TryReadPhysicsConfigNotices(parametersJson).Count > 0 ||
             InternalMugshotMetadata.TryReadMissingOutfitAssets(parametersJson).Count > 0))
        {
            Trace("  Internal: outfit-assets icon disabled but PNG carries outfit-asset stamps");
            return true;
        }
        if (!_settings.InternalMugshot.ShowDataFolderAssetsIcon &&
            InternalMugshotMetadata.TryReadDataFolderAssets(parametersJson).Count > 0)
        {
            Trace("  Internal: data-folder-assets icon disabled but PNG carries data-folder-asset stamp");
            return true;
        }

        // Settings drift (gated on AutoUpdateStaleMugshots). The hash is
        // schema-versioned: each pipeline_schema bump is append-only, so
        // a v0 PNG's hash can be reproduced from current cfg by stopping
        // at the v0 boundary. This lets us add new toggles in v(N+1)
        // without invalidating v(N) PNGs — their stamped hash includes
        // only v(N) fields and the comparison hash is recomputed at
        // matching v(N), so the toggle flip in v(N+1) doesn't drift the
        // comparison. Older PNGs stay "in spec at the time they were
        // generated" until the user manually regenerates them.
        if (_settings.AutoUpdateStaleMugshots)
        {
            int pngSchema = root[InternalMugshotMetadata.PipelineSchemaKey]?.Value<int?>() ?? 0;
            string pngHash = root["settings_hash"]?.Value<string>() ?? "";
            // v12 folds the outfit identity into the hash; recompute with the
            // current identity when available, else the stamped one so the
            // hash comparison stays neutral on outfit when no provider is supplied (the
            // ungated identity check above is the authoritative outfit gate).
            string currentHash = InternalMugshotMetadata.ComputeSettingsHashAtSchema(
                _settings.InternalMugshot, pngSchema, curOutfit, curHeadgear,
                currentOutfitIdentity ?? stampedOutfitIdentity);
            if (!string.Equals(pngHash, currentHash, StringComparison.OrdinalIgnoreCase))
            {
                Trace($"  Internal: settings-hash drift schema={pngSchema} png={pngHash[..Math.Min(8, pngHash.Length)]}.. current={currentHash[..Math.Min(8, currentHash.Length)]}..");
                return true;
            }
        }

        return false;
    }
}
