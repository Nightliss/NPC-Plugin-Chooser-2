using System.Collections.ObjectModel;
using FluentAssertions;
using NPC2.Core.Services;
using SkiaSharp;
using Xunit;

namespace NPC2.Core.Tests;

public class ImagePackerTests
{
    private sealed class FakeImage : IHasMugshotImage
    {
        public double ImageWidth { get; set; }
        public double ImageHeight { get; set; }
        public int OriginalPixelWidth { get; set; }
        public int OriginalPixelHeight { get; set; }
        public double OriginalDipWidth { get; set; }
        public double OriginalDipHeight { get; set; }
        public double OriginalDipDiagonal { get; set; }
        public bool HasMugshot { get; set; }
        public bool IsVisible { get; set; } = true;
        public string ImagePath { get; set; } = string.Empty;
        public SKBitmap? Source { get; set; }
        public SKBitmap? Applied { get; private set; }

        public SKBitmap? GetSourceBitmap() => Source;

        public void ApplyNormalizedMugshot(SKBitmap bitmap)
        {
            Applied?.Dispose();
            Applied = bitmap;
        }
    }

    private static FakeImage Img(double w, double h, bool visible = true) => new()
    {
        OriginalDipWidth = w,
        OriginalDipHeight = h,
        OriginalPixelWidth = (int)w,
        OriginalPixelHeight = (int)h,
        IsVisible = visible,
    };

    private static ObservableCollection<IHasMugshotImage> Coll(params IHasMugshotImage[] items) =>
        new(items);

    /// <summary>
    /// Runs the public packer in its no-decode mode and captures the <see cref="PackingResult"/>
    /// raised by the <see cref="ImagePacker.PackingCompleted"/> event.
    /// </summary>
    private static (double scale, PackingResult? result) Pack(
        ImagePacker packer,
        ObservableCollection<IHasMugshotImage> images,
        double availableHeight, double availableWidth,
        int margin, int maxToFit = 50, CancellationToken token = default)
    {
        PackingResult? captured = null;
        void Handler(object? s, ImagePacker.PackingCompletedEventArgs e) => captured = e.Result;
        packer.PackingCompleted += Handler;
        try
        {
            double scale = packer.FitOriginalImagesToContainer(
                images, availableHeight, availableWidth, margin,
                normalizeAndCropImages: false, maxMugshotsToFit: maxToFit, token: token);
            return (scale, captured);
        }
        finally
        {
            packer.PackingCompleted -= Handler;
        }
    }

    // ---- empty / invisible / excluded sets ---------------------------------------------------

    [Fact]
    public void EmptyCollectionReturnsScaleOneAndFiresZeroResult()
    {
        var packer = new ImagePacker();
        (double scale, PackingResult? result) = Pack(packer, Coll(), availableHeight: 1000, availableWidth: 1000, margin: 0);

        scale.Should().Be(1.0);
        result.Should().Be(new PackingResult(0, 0));
    }

    [Fact]
    public void AllInvisibleTreatedAsEmptyZeroesSizesAndReturnsOne()
    {
        var packer = new ImagePacker();
        FakeImage a = Img(100, 100, visible: false);
        FakeImage b = Img(200, 200, visible: false);
        a.ImageWidth = 42; a.ImageHeight = 42; // pre-existing values must be cleared

        (double scale, PackingResult? result) = Pack(packer, Coll(a, b), 1000, 1000, margin: 0);

        scale.Should().Be(1.0);
        result.Should().Be(new PackingResult(0, 0));
        a.ImageWidth.Should().Be(0);
        a.ImageHeight.Should().Be(0);
        b.ImageWidth.Should().Be(0);
        b.ImageHeight.Should().Be(0);
    }

    [Fact]
    public void ZeroOriginalDipImagesAreExcludedFromVisibleSet()
    {
        var packer = new ImagePacker();
        FakeImage zeroW = Img(0, 100);   // width 0 -> excluded
        FakeImage zeroH = Img(100, 0);   // height 0 -> excluded

        (double scale, PackingResult? result) = Pack(packer, Coll(zeroW, zeroH), 1000, 1000, margin: 0);

        // No qualifying visible images -> empty-set path.
        scale.Should().Be(1.0);
        result.Should().Be(new PackingResult(0, 0));
        zeroW.ImageWidth.Should().Be(0);
        zeroH.ImageHeight.Should().Be(0);
    }

    [Fact]
    public void MixedVisibilityOnlyVisiblePositiveImagesCount()
    {
        var packer = new ImagePacker();
        FakeImage visible = Img(100, 100, visible: true);
        FakeImage hidden = Img(100, 100, visible: false);
        hidden.ImageWidth = 99; hidden.ImageHeight = 99;

        (double scale, PackingResult? _) = Pack(packer, Coll(visible, hidden), 1000, 1000, margin: 0);

        scale.Should().BeGreaterThan(0);
        // Hidden image is zeroed; visible image is scaled.
        hidden.ImageWidth.Should().Be(0);
        hidden.ImageHeight.Should().Be(0);
        visible.ImageWidth.Should().BeApproximately(100 * scale, 1e-6);
        visible.ImageHeight.Should().BeApproximately(100 * scale, 1e-6);
    }

    // ---- single image fits ------------------------------------------------------------------

    [Fact]
    public void SingleImageFitsContainerScalesToFitAndReportsFinalSize()
    {
        var packer = new ImagePacker();
        FakeImage img = Img(100, 100);

        // Container 1000x1000, no margin: one 100x100 image can grow to the high cap (min(10, 10, 10)=10).
        (double scale, PackingResult? result) = Pack(packer, Coll(img), 1000, 1000, margin: 0);

        scale.Should().BeApproximately(10.0, 0.01); // high cap is 10.0
        img.ImageWidth.Should().BeApproximately(100 * scale, 1e-6);
        img.ImageHeight.Should().BeApproximately(100 * scale, 1e-6);
        result!.DefinitiveWidth.Should().BeApproximately(img.ImageWidth, 1e-6);
        result.DefinitiveHeight.Should().BeApproximately(img.ImageHeight, 1e-6);
    }

    [Fact]
    public void SingleImageNonSquareContainerLimitedByTighterAxis()
    {
        var packer = new ImagePacker();
        FakeImage img = Img(100, 50); // wide aspect

        // height 100, width 1000, no margin. effectiveH=50 -> high<=100/50=2; effectiveW=100 -> high<=1000/100=10.
        // Tighter axis (height) caps scale at 2.0.
        (double scale, PackingResult? _) = Pack(packer, Coll(img), availableHeight: 100, availableWidth: 1000, margin: 0);

        scale.Should().BeApproximately(2.0, 0.01);
    }

    // ---- oversized collapse -----------------------------------------------------------------

    [Fact]
    public void OversizedByMarginCannotPackCollapsesToZeroScale()
    {
        var packer = new ImagePacker();
        FakeImage img = Img(10, 10);

        // Margin alone (2*600 = 1200) exceeds the 1000-wide container regardless of scale,
        // so CanPackAll never succeeds and the search collapses low to 0.
        (double scale, PackingResult? _) = Pack(packer, Coll(img), availableHeight: 1000, availableWidth: 1000, margin: 600);

        scale.Should().Be(0.0);
        img.ImageWidth.Should().Be(0);
        img.ImageHeight.Should().Be(0);
    }

    // ---- maxMugshotsToFit limit -------------------------------------------------------------

    [Fact]
    public void MaxMugshotsToFitLimitsImagesConsideredForScale()
    {
        var packer = new ImagePacker();
        // Many 100x100 images in a small container; capping the count to 1 lets the single
        // considered image scale large, whereas considering all of them would force a tiny scale.
        ObservableCollection<IHasMugshotImage> images = Coll(Enumerable.Range(0, 20).Select(_ => (IHasMugshotImage)Img(100, 100)).ToArray());

        (double scaleCapped, PackingResult? _) = Pack(packer, images, availableHeight: 250, availableWidth: 250, margin: 0, maxToFit: 1);

        // One 100x100 in 250x250 -> scale 2.5 (min(10, 2.5, 2.5)).
        scaleCapped.Should().BeApproximately(2.5, 0.01);

        (double scaleAll, PackingResult? _) = Pack(packer, images, availableHeight: 250, availableWidth: 250, margin: 0, maxToFit: 50);
        scaleAll.Should().BeLessThan(scaleCapped, "packing all 20 images into the same box forces a smaller scale");
    }

    // ---- margin lowers scale ----------------------------------------------------------------

    [Fact]
    public void MarginLowersAchievableScale()
    {
        var packer = new ImagePacker();

        (double noMargin, PackingResult? _) = Pack(packer, Coll(Img(100, 100)), 300, 300, margin: 0);
        (double withMargin, PackingResult? _) = Pack(packer, Coll(Img(100, 100)), 300, 300, margin: 50);

        // effective dim grows from 100 to 200, halving the cap from 3.0 to 1.5.
        noMargin.Should().BeApproximately(3.0, 0.01);
        withMargin.Should().BeApproximately(1.5, 0.01);
        withMargin.Should().BeLessThan(noMargin);
    }

    // ---- cancellation -----------------------------------------------------------------------

    [Fact]
    public void PreCancelledTokenWithVisibleImagesThrowsOperationCanceled()
    {
        var packer = new ImagePacker();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Action act = () => packer.FitOriginalImagesToContainer(
            Coll(Img(100, 100)), 1000, 1000, 0,
            normalizeAndCropImages: false, maxMugshotsToFit: 50, token: cts.Token);

        act.Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public void PreCancelledTokenEmptySetDoesNotThrowReturnsOne()
    {
        var packer = new ImagePacker();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Empty set short-circuits before any token check, so cancellation is irrelevant here.
        double scale = packer.FitOriginalImagesToContainer(
            Coll(), 1000, 1000, 0,
            normalizeAndCropImages: false, maxMugshotsToFit: 50, token: cts.Token);

        scale.Should().Be(1.0);
    }

    // ---- CalculatePackerScale (private, via Reflect) ----------------------------------------

    [Fact]
    public void CalculatePackerScaleEmptyDimensionsReturnsHighCap()
    {
        var packer = new ImagePacker();
        var dims = new List<(double Width, double Height)>();

        // No dimensions: high stays 10.0, CanPackAll over an empty list is vacuously true,
        // so the search converges up to the cap.
        double scale = Reflect.Invoke<double>(packer, "CalculatePackerScale",
            dims, 1000.0, 1000.0, 0, CancellationToken.None);

        scale.Should().BeApproximately(10.0, 0.01);
    }

    [Fact]
    public void CalculatePackerScaleSingleSquareMatchesContainerRatio()
    {
        var packer = new ImagePacker();
        var dims = new List<(double Width, double Height)> { (100, 100) };

        double scale = Reflect.Invoke<double>(packer, "CalculatePackerScale",
            dims, 400.0, 400.0, 0, CancellationToken.None);

        // 100 -> fits 400 at scale 4.0.
        scale.Should().BeApproximately(4.0, 0.01);
    }

    [Fact]
    public void CalculatePackerScalePreCancelledThrows()
    {
        var packer = new ImagePacker();
        var dims = new List<(double Width, double Height)> { (100, 100) };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Action act = () => Reflect.Invoke<double>(packer, "CalculatePackerScale",
            dims, 1000.0, 1000.0, 0, cts.Token);

        // Reflection wraps the thrown exception; assert on the inner cause.
        act.Should().Throw<System.Reflection.TargetInvocationException>()
            .WithInnerException<OperationCanceledException>();
    }

    // ---- CanPackAll (private, via Reflect) --------------------------------------------------

    [Fact]
    public void CanPackAllEmptyListIsVacuouslyTrue()
    {
        var packer = new ImagePacker();
        var dims = new List<(double Width, double Height)>();

        bool ok = Reflect.Invoke<bool>(packer, "CanPackAll",
            dims, 1.0, 100.0, 100.0, 0, CancellationToken.None);

        ok.Should().BeTrue();
    }

    [Fact]
    public void CanPackAllSingleImageWithinBoundsReturnsTrue()
    {
        var packer = new ImagePacker();
        var dims = new List<(double Width, double Height)> { (50, 50) };

        // 50*1 + 0 margin = 50 <= 100 on both axes.
        bool ok = Reflect.Invoke<bool>(packer, "CanPackAll",
            dims, 1.0, 100.0, 100.0, 0, CancellationToken.None);

        ok.Should().BeTrue();
    }

    [Fact]
    public void CanPackAllSingleImageTooWideReturnsFalse()
    {
        var packer = new ImagePacker();
        var dims = new List<(double Width, double Height)> { (200, 50) };

        // itemW = 200 > container width 100 -> immediately false.
        bool ok = Reflect.Invoke<bool>(packer, "CanPackAll",
            dims, 1.0, 100.0, 100.0, 0, CancellationToken.None);

        ok.Should().BeFalse();
    }

    [Fact]
    public void CanPackAllWrapsToNewRowWhenRowExceedsWidth()
    {
        var packer = new ImagePacker();
        // Three 40x40 tiles: two fit per 100-wide row (40+40=80<=100, third wraps).
        var dims = new List<(double Width, double Height)> { (40, 40), (40, 40), (40, 40) };

        // Container 100x100: rows hold 2 tiles (height 40 each). Third wraps to row 2 (y 40..80) -> fits.
        bool fits = Reflect.Invoke<bool>(packer, "CanPackAll",
            dims, 1.0, 100.0, 100.0, 0, CancellationToken.None);
        fits.Should().BeTrue();

        // Same tiles in a 100x60 container: second row would land at y=40..80 > 60 -> cannot pack.
        bool tooShort = Reflect.Invoke<bool>(packer, "CanPackAll",
            dims, 1.0, 100.0, 60.0, 0, CancellationToken.None);
        tooShort.Should().BeFalse();
    }

    [Fact]
    public void CanPackAllMarginCountedTwicePerAxis()
    {
        var packer = new ImagePacker();
        var dims = new List<(double Width, double Height)> { (80, 80) };

        // 80 + 2*15 = 110 > 100 width -> false once margin is added.
        bool ok = Reflect.Invoke<bool>(packer, "CanPackAll",
            dims, 1.0, 100.0, 100.0, 15, CancellationToken.None);

        ok.Should().BeFalse();
    }

    // ---- GetImageDimensions (public static) -------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GetImageDimensionsNullOrEmptyPathReturnsZeros(string? path)
    {
        (int PixelWidth, int PixelHeight, double DipWidth, double DipHeight) dims = ImagePacker.GetImageDimensions(path!);
        dims.Should().Be((0, 0, 0.0, 0.0));
    }

    [Fact]
    public void GetImageDimensionsMissingFileReturnsZeros()
    {
        using var tmp = new TempDir();
        string missing = System.IO.Path.Combine(tmp.Path, "does-not-exist.png");

        ImagePacker.GetImageDimensions(missing).Should().Be((0, 0, 0.0, 0.0));
    }

    [Fact]
    public void GetImageDimensionsEmptyFileReturnsZeros()
    {
        using var tmp = new TempDir();
        string empty = tmp.WriteText("empty.png", string.Empty); // zero-length file

        ImagePacker.GetImageDimensions(empty).Should().Be((0, 0, 0.0, 0.0));
    }

    [Fact]
    public void GetImageDimensionsNonImageContentReturnsZeros()
    {
        using var tmp = new TempDir();
        string notAnImage = tmp.WriteText("notanimage.png", "this is plain text, not a PNG");

        ImagePacker.GetImageDimensions(notAnImage).Should().Be((0, 0, 0.0, 0.0));
    }

    // ---- PackingCompleted event semantics ---------------------------------------------------

    [Fact]
    public void PackingCompletedFiresOncePerCallWithFinalDimensions()
    {
        var packer = new ImagePacker();
        var results = new List<PackingResult>();
        packer.PackingCompleted += (_, e) => results.Add(e.Result);

        FakeImage img = Img(100, 100);
        double scale = packer.FitOriginalImagesToContainer(
            Coll(img), 1000, 1000, 0, normalizeAndCropImages: false);

        results.Should().ContainSingle();
        results[0].DefinitiveWidth.Should().BeApproximately(100 * scale, 1e-6);
        results[0].DefinitiveHeight.Should().BeApproximately(100 * scale, 1e-6);
    }

    [Fact]
    public void PackingResultRecordEqualityHoldsByValue()
    {
        new PackingResult(12.5, 30.0).Should().Be(new PackingResult(12.5, 30.0));
        new PackingResult(12.5, 30.0).Should().NotBe(new PackingResult(12.5, 31.0));
    }

    // ---- splitter-position sweep -------------------------------------------------------------
    // The GridSplitter changes only the mugshot pane's available WIDTH, and that width reaches
    // the packer solely as the availableWidth argument. These sweep the full travel range of the
    // NPCs view's splitter (right pane MinWidth 250 up to grid 1600 - list MinWidth 200 - splitter 5)
    // to pin the three properties the persisted-splitter feature depends on.

    /// <summary>Right-pane widths spanning the NPCs view splitter's real travel range.</summary>
    private static readonly double[] SplitterPaneWidths =
        { 250, 300, 400, 550, 700, 850, 1000, 1200, 1395 };

    [Fact]
    public void SplitterSweepPackedLayoutFitsContainerAtEveryWidth()
    {
        var packer = new ImagePacker();
        const double Height = 800;
        const int Margin = 2;

        foreach (double width in SplitterPaneWidths)
        {
            ObservableCollection<IHasMugshotImage> images = Coll(Img(256, 384), Img(256, 384), Img(256, 384), Img(256, 384), Img(256, 384));
            (double scale, PackingResult? _) = Pack(packer, images, Height, width, Margin);

            // The chosen scale must genuinely fit — re-run the packer's own feasibility check.
            var dims = images.Select(i => (i.OriginalDipWidth, i.OriginalDipHeight)).ToList();
            bool fits = Reflect.Invoke<bool>(packer, "CanPackAll",
                dims, scale, width, Height, Margin, CancellationToken.None);

            fits.Should().BeTrue($"the packed layout must fit a {width}px pane");

            // And no single item may overflow the pane horizontally.
            foreach (IHasMugshotImage? img in images.Where(i => i.IsVisible))
            {
                (img.ImageWidth + 2 * Margin).Should().BeLessThanOrEqualTo(width + 1e-6);
            }
        }
    }

    [Fact]
    public void SplitterSweepWiderPaneNeverShrinksImages()
    {
        var packer = new ImagePacker();
        const double Height = 800;
        double previousScale = -1;

        foreach (double width in SplitterPaneWidths)
        {
            ObservableCollection<IHasMugshotImage> images = Coll(Img(256, 384), Img(256, 384), Img(256, 384), Img(256, 384), Img(256, 384));
            (double scale, PackingResult? _) = Pack(packer, images, Height, width, margin: 2);

            // Widening the pane can only add room, so the achievable scale is monotonic.
            // Tolerance covers the binary search's 0.001 convergence epsilon.
            scale.Should().BeGreaterThanOrEqualTo(previousScale - 0.002,
                $"dragging the splitter to give the pane {width}px must not shrink the mugshots");
            previousScale = scale;
        }
    }

    [Fact]
    public void SplitterSweepReturningToAWidthReproducesTheSameLayout()
    {
        // The packer must be stateless across calls: dragging the splitter out and back
        // (or restoring a saved position at startup) must land on the identical layout,
        // never a hysteresis-drifted one.
        var packer = new ImagePacker();
        const double Height = 800;
        const double OriginalWidth = 550;

        ObservableCollection<IHasMugshotImage> images = Coll(Img(256, 384), Img(300, 300), Img(256, 384), Img(512, 512));
        (double baseline, PackingResult? baselineResult) = Pack(packer, images, Height, OriginalWidth, margin: 2);
        var baselineSizes = images.Select(i => (i.ImageWidth, i.ImageHeight)).ToList();

        // Drag all over the range, then come back.
        foreach (double width in SplitterPaneWidths)
        {
            Pack(packer, images, Height, width, margin: 2);
        }

        (double returned, PackingResult? returnedResult) = Pack(packer, images, Height, OriginalWidth, margin: 2);

        returned.Should().Be(baseline);
        returnedResult.Should().Be(baselineResult);
        images.Select(i => (i.ImageWidth, i.ImageHeight)).Should().Equal(baselineSizes);
    }

    private static string WritePng(TempDir tmp, string name, int width, int height, SKColor left, SKColor middle, SKColor right)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var paint = new SKPaint();
            float third = width / 3f;
            paint.Color = left;
            canvas.DrawRect(0, 0, third, height, paint);
            paint.Color = middle;
            canvas.DrawRect(third, 0, third, height, paint);
            paint.Color = right;
            canvas.DrawRect(2 * third, 0, width - 2 * third, height, paint);
        }

        using SKData data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        string path = tmp.Combine(name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static FakeImage FileTile(string path, int w, int h) => new()
    {
        ImagePath = path,
        OriginalPixelWidth = w,
        OriginalPixelHeight = h,
        OriginalDipWidth = w,
        OriginalDipHeight = h,
    };

    [Fact]
    public void CenterCropResizeWideSourceKeepsTheCenteredColumnsAtTheExactTargetSize()
    {
        using var tmp = new TempDir();
        using var source = SKBitmap.Decode(WritePng(tmp, "wide.png", 900, 300, SKColors.Red, SKColors.Lime, SKColors.Blue));

        using SKBitmap result = ImagePacker.CenterCropResize(source, 300, 300);

        (result.Width, result.Height).Should().Be((300, 300));
        result.GetPixel(5, 150).Should().Be(SKColors.Lime);
        result.GetPixel(294, 150).Should().Be(SKColors.Lime);
    }

    [Fact]
    public void CenterCropResizeUpscalesSmallSources()
    {
        using var tmp = new TempDir();
        using var source = SKBitmap.Decode(WritePng(tmp, "small.png", 90, 40, SKColors.Red, SKColors.Lime, SKColors.Blue));

        using SKBitmap result = ImagePacker.CenterCropResize(source, 795, 795);

        (result.Width, result.Height).Should().Be((795, 795));
        result.GetPixel(397, 397).Should().Be(SKColors.Lime);
    }

    [Fact]
    public void NormalizingPacksOffSizeFilesToTheModeSizeAndLeavesOthersUntouched()
    {
        using var tmp = new TempDir();
        FakeImage a = FileTile(WritePng(tmp, "a.png", 100, 100, SKColors.Red, SKColors.Lime, SKColors.Blue), 100, 100);
        FakeImage b = FileTile(WritePng(tmp, "b.png", 100, 100, SKColors.Red, SKColors.Lime, SKColors.Blue), 100, 100);
        FakeImage odd = FileTile(WritePng(tmp, "odd.png", 300, 150, SKColors.Red, SKColors.Lime, SKColors.Blue), 300, 150);

        new ImagePacker().FitOriginalImagesToContainer(Coll(a, b, odd), 1000, 1000, 5, normalizeAndCropImages: true);

        a.Applied.Should().BeNull();
        odd.Applied.Should().NotBeNull();
        (odd.Applied!.Width, odd.Applied.Height).Should().Be((100, 100));
        odd.Applied.GetPixel(50, 50).Should().Be(SKColors.Lime);
        (odd.OriginalPixelWidth, odd.OriginalPixelHeight).Should().Be((100, 100));
        odd.OriginalDipDiagonal.Should().BeApproximately(Math.Sqrt(2) * 100, 1e-9);
        odd.ImageWidth.Should().Be(a.ImageWidth);
    }

    [Fact]
    public void NormalizingReleasesTheSourceFileAfterLoading()
    {
        using var tmp = new TempDir();
        FakeImage a = FileTile(WritePng(tmp, "a.png", 50, 50, SKColors.Red, SKColors.Lime, SKColors.Blue), 50, 50);
        FakeImage b = FileTile(WritePng(tmp, "b.png", 50, 50, SKColors.Red, SKColors.Lime, SKColors.Blue), 50, 50);
        string oddPath = WritePng(tmp, "odd.png", 200, 100, SKColors.Red, SKColors.Lime, SKColors.Blue);

        new ImagePacker().FitOriginalImagesToContainer(Coll(a, b, FileTile(oddPath, 200, 100)), 500, 500, 0, normalizeAndCropImages: true);

        File.Delete(oddPath);
        File.Exists(oddPath).Should().BeFalse();
    }

    [Fact]
    public void NormalizingSkipsTilesWhoseFileIsMissing()
    {
        FakeImage a = FileTile("a.png", 100, 100);
        FakeImage missing = FileTile("/nonexistent/odd.png", 300, 150);

        new ImagePacker().FitOriginalImagesToContainer(Coll(a, FileTile("b.png", 100, 100), missing), 1000, 1000, 0, normalizeAndCropImages: true);

        missing.Applied.Should().BeNull();
        (missing.OriginalPixelWidth, missing.OriginalPixelHeight).Should().Be((300, 150));
        missing.ImageWidth.Should().BeGreaterThan(0);
        missing.ImageHeight.Should().BeGreaterThan(0);
    }

    [Fact]
    public void NormalizingResizesATileThatHasOnlyAnInMemorySource()
    {
        using var source = new SKBitmap(300, 150);
        source.Erase(SKColors.Lime);
        FakeImage a = FileTile("a.png", 100, 100);
        FakeImage inMemory = FileTile("in-memory", 300, 150);
        inMemory.Source = source;

        new ImagePacker().FitOriginalImagesToContainer(Coll(a, FileTile("b.png", 100, 100), inMemory), 1000, 1000, 0, normalizeAndCropImages: true);

        inMemory.Applied.Should().NotBeNull();
        (inMemory.Applied!.Width, inMemory.Applied.Height).Should().Be((100, 100));
        (inMemory.OriginalPixelWidth, inMemory.OriginalPixelHeight).Should().Be((100, 100));
        inMemory.ImageWidth.Should().BeGreaterThan(0);
        inMemory.ImageWidth.Should().Be(a.ImageWidth);
        inMemory.ImageHeight.Should().Be(a.ImageHeight);
    }
}
