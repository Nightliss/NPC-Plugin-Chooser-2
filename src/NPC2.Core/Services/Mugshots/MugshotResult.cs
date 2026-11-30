namespace NPC2.Core.Services.Mugshots;

/// <summary>One mugshot attempt: the PNG exists only for <see cref="MugshotOutcome.Rendered"/>; missing textures leave it a wireframe render with warnings.</summary>
public sealed record MugshotResult(
    MugshotOutcome Outcome,
    byte[]? Png,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> MissingMeshes,
    IReadOnlyList<string> MissingTextures)
{
    public static MugshotResult NotRendered(string reason) => new(MugshotOutcome.NotRendered, null, [reason], [], []);

    /// <summary>Applies the outcome policy: a render missing any mesh is discarded, missing textures are kept as warnings.</summary>
    public static MugshotResult FromRender(byte[] png, IReadOnlyList<string> warnings, IReadOnlyList<string> missingMeshes, IReadOnlyList<string> missingTextures) =>
        missingMeshes.Count > 0
            ? new MugshotResult(MugshotOutcome.MissingMeshes, null, warnings, missingMeshes, missingTextures)
            : new MugshotResult(MugshotOutcome.Rendered, png, warnings, missingMeshes, missingTextures);
}
