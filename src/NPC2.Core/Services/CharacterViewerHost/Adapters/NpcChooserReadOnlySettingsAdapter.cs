using System.ComponentModel;
using NPC2.Core.Models;
using SkyRender;
using SkyRender.Character;

namespace NPC2.Core.Services.CharacterViewerHost.Adapters;

/// <summary>The renderer's settings over the persisted Settings; writes are ignored, for hosts that save nothing.</summary>
public sealed class NpcChooserReadOnlySettingsAdapter(Settings settings) : ICharacterViewerSettings
{
    private readonly ModelRenderSettings _cache = new(settings);
    private readonly InternalMugshotSettings _cfg = settings.InternalMugshot;

    public event PropertyChangedEventHandler? PropertyChanged
    {
        add { }
        remove { }
    }

    public string CharacterViewerLightingLayout { get => _cfg.LightingLayoutName ?? ""; set { } }
    public string CharacterViewerLightingColorScheme { get => _cfg.LightingColorSchemeName ?? ""; set { } }
    public IList<LightingLayout> UserLightingLayouts => _cfg.UserLightingLayouts;
    public IList<LightingColorScheme> UserLightingColorSchemes => _cfg.UserLightingColorSchemes;
    public bool CharacterViewerVerboseLog { get => _cfg.VerboseLog; set { } }
    public RenderCacheMode CacheMode => _cache.CacheMode;
    public long FixedCacheBudgetBytes => _cache.FixedCacheBudgetBytes;
    public double FreeRamCachePercent => _cache.FreeRamCachePercent;
}
