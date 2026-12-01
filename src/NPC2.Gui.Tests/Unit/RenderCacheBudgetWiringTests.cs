using Autofac;
using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Gui.Tests.TestSupport;
using SkyRender;
using SkyRender.Character;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>The cache-mode setting must reach the renderer's decode-cache byte budget, not only the settings UI.</summary>
[Collection(StaticStateGroup.Name)]
public sealed class RenderCacheBudgetWiringTests
{
    private static double PixelCacheFraction() =>
        Reflect.GetStaticField<double>(typeof(AssetCache), "PixelCacheFreeRamFraction");

    private static long PixelBudgetFor(RenderCacheMode mode, double fixedGb)
    {
        using var harness = new GuiHarness();
        IContainer container = harness.Build();
        Settings settings = container.Resolve<Settings>();
        settings.InternalMugshot.CacheMode = mode;
        settings.InternalMugshot.CacheFixedBudgetGB = fixedGb;
        AssetCache cache = container.Resolve<CharacterPreviewCache>().Assets;
        return Reflect.GetField<long>(cache, "_pixelBudgetBytes");
    }

    [Fact]
    public void DisabledModeHasNoPixelBudget() => PixelBudgetFor(RenderCacheMode.Disabled, 4.0).Should().Be(0);

    [Fact]
    public void FixedRamModeSizesThePixelCacheFromTheFixedPool()
    {
        double gb = 1024.0 * 1024 * 1024;
        long budget = PixelBudgetFor(RenderCacheMode.FixedRam, 4.0);

        budget.Should().BeGreaterThan(0);
        budget.Should().BeLessThanOrEqualTo((long)(4.0 * PixelCacheFraction() * gb) + 1,
            "the fixed pool times the pixel fraction is the target (a low-RAM machine may clamp it lower)");
    }

    [Fact]
    public void PercentFreeRamModeGivesAPositiveBudget() =>
        PixelBudgetFor(RenderCacheMode.PercentFreeRam, 4.0).Should().BeGreaterThan(0);
}
