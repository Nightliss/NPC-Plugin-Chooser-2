using System.Diagnostics.CodeAnalysis;
using NPC2.Core.Services.OutfitDistribution;
using SkyRender.Character;
using SkyRender.Character.Offscreen;
using SkyRender.Offscreen;

namespace NPC2.Core.Services.Mugshots;

/// <summary>Extra request wiring a host adds on top of the shared render request; every output list is filled by the renderer.</summary>
public sealed record MugshotRequestHooks
{
    public Action<string>? DiagnosticLog { get; init; }
    public RenderTimings? Timings { get; init; }
    public List<string>? DataFolderFallbackPaths { get; init; }
    public List<string>? PrewarmFallbackPaths { get; init; }
}

/// <summary>A resolved NPC and its render request; the lists fill during <see cref="MugshotGenerator.RenderPreparedAsync"/>.</summary>
public sealed record PreparedMugshot(
    ResolvedNpcMeshPaths Paths,
    NpcRenderRequest Request,
    List<string> MissingMeshes,
    List<string> MissingTextures,
    List<string> MissingOutfitTextures,
    List<MeshOverrideWarning> OverrideWarnings,
    OutfitDisplayResult OutfitDisplay,
    bool IncludeDefaultOutfit,
    bool IncludeHeadgear);

public sealed record RenderedMugshot(byte[]? Png, long PrewarmMs, long RenderMs);

/// <summary>Either a <see cref="PreparedMugshot"/> or the failure that stopped preparing it.</summary>
public sealed class PrepareResult
{
    private readonly PreparedMugshot? _prepared;
    private readonly MugshotResult? _failure;

    private PrepareResult(PreparedMugshot? prepared, MugshotResult? failure)
    {
        _prepared = prepared;
        _failure = failure;
    }

    public static PrepareResult Success(PreparedMugshot prepared) => new(prepared, null);

    public static PrepareResult Fail(MugshotResult failure) => new(null, failure);

    public bool TryGet([NotNullWhen(true)] out PreparedMugshot? prepared, [NotNullWhen(false)] out MugshotResult? failure)
    {
        prepared = _prepared;
        failure = _failure;
        return _prepared != null;
    }
}
