using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services.ModIssues;
using SkyRender.Character;

namespace NPC2.Core.Services.CharacterViewerHost.Adapters;

/// <summary>The renderer's mesh-path source over the resolver, scoped to the saved appearance selection; satisfies the preview cache's constructor.</summary>
public sealed class NpcChooserNpcMeshDataSourceAdapter(NpcMeshResolver resolver, EnvironmentStateProvider env) : INpcMeshDataSource
{
    public ResolvedNpcMeshPaths? Resolve(NpcIdentity identity) =>
        FormKey.TryFactory(identity.CacheKey, out FormKey key) ? resolver.ResolveForActiveSelection(key) : null;

    public object? CurrentInvalidationToken => env.LinkCache;
}
