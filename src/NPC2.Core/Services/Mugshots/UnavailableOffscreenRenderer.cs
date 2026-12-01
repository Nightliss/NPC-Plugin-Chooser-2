using SkyRender.Offscreen;

namespace NPC2.Core.Services.Mugshots;

/// <summary>Stands in when the off-screen OpenGL context cannot be created, so the app keeps running and every render reports why it cannot.</summary>
public sealed class UnavailableOffscreenRenderer(string reason) : IOffscreenRenderer
{
    public Task<byte[]> RenderToPngAsync(OffscreenRenderRequest request) => Task.FromException<byte[]>(Unavailable());

    public Task<byte[]> RenderToBgra32Async(OffscreenRenderRequest request) => Task.FromException<byte[]>(Unavailable());

    public void InvalidateCaches()
    {
    }

    public Task PrewarmAsync(OffscreenRenderRequest request) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private RendererUnavailableException Unavailable() => new("Mugshot rendering is unavailable: " + reason);
}

public sealed class RendererUnavailableException(string message) : InvalidOperationException(message);
