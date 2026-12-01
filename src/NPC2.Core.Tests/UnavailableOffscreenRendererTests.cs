using FluentAssertions;
using NPC2.Core.Services.Mugshots;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class UnavailableOffscreenRendererTests
{
    [Fact]
    public async Task RenderFaultsTheTaskInsteadOfThrowingSynchronously()
    {
        var renderer = new UnavailableOffscreenRenderer("no display");

        Task<byte[]> task = renderer.RenderToPngAsync(null!);

        (await task.Awaiting(t => t).Should().ThrowAsync<RendererUnavailableException>()).Which.Message.Should().Contain("no display");
        await renderer.PrewarmAsync(null!);
    }
}
