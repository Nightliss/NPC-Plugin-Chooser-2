using SkyRender;
using NPC_Plugin_Chooser_2.Models;

namespace NPC_Plugin_Chooser_2.BackEnd.CharacterViewerHost;

/// <summary>The decode-cache settings SkyRender's mesh builder reads, taken from the persisted settings.</summary>
public sealed class ModelRenderSettings : IRenderSettings
{
    private readonly InternalMugshotSettings _settings;

    public ModelRenderSettings(Settings settings) => _settings = settings.InternalMugshot;

    public RenderCacheMode CacheMode => _settings.CacheMode;
    public long FixedCacheBudgetBytes => (long)(Math.Max(0, _settings.CacheFixedBudgetGB) * 1024L * 1024L * 1024L);
    public double FreeRamCachePercent => Math.Clamp(_settings.CacheFreeRamPercent, 0, 100);
}
