using System.Collections.ObjectModel;
using System.Diagnostics;
using SkiaSharp;

namespace NPC2.Core.Services;

public record PackingResult(double DefinitiveWidth, double DefinitiveHeight);

public class ImagePacker
{
    public event EventHandler<PackingCompletedEventArgs>? PackingCompleted;

    public class PackingCompletedEventArgs : EventArgs
    {
        public PackingResult Result { get; }
        public PackingCompletedEventArgs(PackingResult result) { Result = result; }
    }

    public double FitOriginalImagesToContainer(
        ObservableCollection<IHasMugshotImage> imagesToPackCollection,
        double availableHeight, double availableWidth,
        int xamlItemUniformMargin,
        bool normalizeAndCropImages = true,
        int maxMugshotsToFit = 50,
        CancellationToken token = default)
    {
        var visibleImages = imagesToPackCollection
            .Where(x => x.IsVisible && x.OriginalDipWidth > 0 && x.OriginalDipHeight > 0)
            .ToList();

        if (visibleImages.Count == 0)
        {
            foreach (IHasMugshotImage img in imagesToPackCollection)
            {
                img.ImageWidth = 0;
                img.ImageHeight = 0;
            }

            PackingCompleted?.Invoke(this, new PackingCompletedEventArgs(new PackingResult(0, 0)));
            return 1.0;
        }

        double finalPackerScale;

        if (normalizeAndCropImages)
        {
            (int Width, int Height) modePixelSize = visibleImages
                .Select(img => (Width: img.OriginalPixelWidth, Height: img.OriginalPixelHeight))
                .GroupBy(size => size)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .First();

            if (modePixelSize.Width == 0)
            {
                return FitWithOriginalDimensions(imagesToPackCollection, visibleImages, availableHeight, availableWidth,
                    xamlItemUniformMargin, maxMugshotsToFit, token);
            }

            double modeDipWidth = modePixelSize.Width;
            double modeDipHeight = modePixelSize.Height;
            var uniformBaseDimensions = Enumerable
                .Repeat((modeDipWidth, modeDipHeight), Math.Min(visibleImages.Count, maxMugshotsToFit)).ToList();

            finalPackerScale = CalculatePackerScale(uniformBaseDimensions, availableHeight, availableWidth,
                xamlItemUniformMargin, token);

            foreach (IHasMugshotImage? img in visibleImages)
            {
                token.ThrowIfCancellationRequested();

                if (img.OriginalPixelWidth != modePixelSize.Width || img.OriginalPixelHeight != modePixelSize.Height)
                {
                    try
                    {
                        SKBitmap? source = img.GetSourceBitmap();
                        using SKBitmap? decoded = source == null && AppFiles.FileExists(img.ImagePath)
                            ? SKBitmap.Decode(AppFiles.ReadAllBytes(img.ImagePath))
                            : null;
                        source ??= decoded;
                        if (source != null)
                        {
                            img.ApplyNormalizedMugshot(CenterCropResize(source, modePixelSize.Width, modePixelSize.Height));
                            img.OriginalPixelWidth = modePixelSize.Width;
                            img.OriginalPixelHeight = modePixelSize.Height;
                            img.OriginalDipWidth = modePixelSize.Width;
                            img.OriginalDipHeight = modePixelSize.Height;
                            img.OriginalDipDiagonal = Math.Sqrt(img.OriginalDipWidth * img.OriginalDipWidth +
                                                                img.OriginalDipHeight * img.OriginalDipHeight);
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[ImagePacker] ERROR normalizing image {img.ImagePath}: {ex.Message}");
                    }
                }

                img.ImageWidth = modePixelSize.Width * finalPackerScale;
                img.ImageHeight = modePixelSize.Height * finalPackerScale;
            }
        }
        else
        {
            finalPackerScale = FitWithOriginalDimensions(imagesToPackCollection, visibleImages, availableHeight,
                availableWidth, xamlItemUniformMargin, maxMugshotsToFit, token);
        }

        double finalWidth = 0;
        double finalHeight = 0;
        if (visibleImages.Count > 0)
        {
            finalWidth = visibleImages[0].ImageWidth;
            finalHeight = visibleImages[0].ImageHeight;
        }
        PackingCompleted?.Invoke(this, new PackingCompletedEventArgs(new PackingResult(finalWidth, finalHeight)));

        return finalPackerScale;
    }

    private static double FitWithOriginalDimensions(
        ObservableCollection<IHasMugshotImage> fullCollection,
        List<IHasMugshotImage> visibleImages,
        double availableHeight, double availableWidth, int xamlItemUniformMargin,
        int maxMugshotsToFit, CancellationToken token = default)
    {
        var dimensionsToPack = visibleImages.Take(maxMugshotsToFit)
            .Select(img => (img.OriginalDipWidth, img.OriginalDipHeight)).ToList();
        double packerScale =
            CalculatePackerScale(dimensionsToPack, availableHeight, availableWidth, xamlItemUniformMargin, token);

        foreach (IHasMugshotImage img in fullCollection)
        {
            token.ThrowIfCancellationRequested();
            if (img.IsVisible)
            {
                img.ImageWidth = img.OriginalDipWidth * packerScale;
                img.ImageHeight = img.OriginalDipHeight * packerScale;
            }
            else
            {
                img.ImageWidth = 0;
                img.ImageHeight = 0;
            }
        }

        return packerScale;
    }

    private static double CalculatePackerScale(List<(double Width, double Height)> dimensions, double availableHeight,
        double availableWidth, int xamlItemUniformMargin, CancellationToken token = default)
    {
        double low = 0;
        double high = 10.0;
        if (dimensions.Count > 0)
        {
            (double Width, double Height) firstDim = dimensions.First();
            double effectiveW = firstDim.Width + 2 * xamlItemUniformMargin;
            double effectiveH = firstDim.Height + 2 * xamlItemUniformMargin;
            if (effectiveW > 0.001)
            {
                high = Math.Min(high, availableWidth / effectiveW);
            }
            else
            {
                high = 0.001;
            }

            if (effectiveH > 0.001)
            {
                high = Math.Min(high, availableHeight / effectiveH);
            }
            else
            {
                high = Math.Min(high, 0.001);
            }

            high = Math.Max(0.001, high);
        }

        int iterations = 0;
        const int MaxIterations = 100;
        const double Epsilon = 0.001;

        while (high - low > Epsilon && iterations < MaxIterations)
        {
            token.ThrowIfCancellationRequested();
            double mid = low + (high - low) / 2;
            if (mid <= 0)
            {
                low = 0;
                break;
            }

            if (CanPackAll(dimensions, mid, availableWidth, availableHeight, xamlItemUniformMargin, token))
            {
                low = mid;
            }
            else
            {
                high = mid;
            }

            iterations++;
        }

        return Math.Max(0.0, low);
    }

    internal static SKBitmap CenterCropResize(SKBitmap source, int targetWidth, int targetHeight)
    {
        int sw = source.Width, sh = source.Height;
        double scale = Math.Max(targetWidth / (double)sw, targetHeight / (double)sh);
        int cropW = Math.Clamp((int)Math.Round(targetWidth / scale), 1, sw);
        int cropH = Math.Clamp((int)Math.Round(targetHeight / scale), 1, sh);
        int cropX = (sw - cropW) / 2;
        int cropY = (sh - cropH) / 2;

        var target = new SKBitmap(new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(target);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(source, SKRect.Create(cropX, cropY, cropW, cropH), SKRect.Create(0, 0, targetWidth, targetHeight), paint);
        return target;
    }

    private static bool CanPackAll(List<(double Width, double Height)> baseContentSizes, double packerScale,
        double containerWidth, double containerHeight, int xamlItemUniformMargin, CancellationToken token = default)
    {
        double currentX = 0, currentY = 0, rowMaxHeight = 0;
        foreach ((double w, double h) in baseContentSizes)
        {
            token.ThrowIfCancellationRequested();
            double itemW = (w * packerScale) + (2 * xamlItemUniformMargin);
            double itemH = (h * packerScale) + (2 * xamlItemUniformMargin);
            if (itemW > containerWidth || itemH > containerHeight)
            {
                return false;
            }

            if (currentX + itemW > containerWidth)
            {
                currentX = 0;
                currentY += rowMaxHeight;
                rowMaxHeight = 0;
            }

            if (currentY + itemH > containerHeight)
            {
                return false;
            }

            currentX += itemW;
            rowMaxHeight = Math.Max(rowMaxHeight, itemH);
        }

        return true;
    }

    public static (int PixelWidth, int PixelHeight, double DipWidth, double DipHeight) GetImageDimensions(string imagePath)
    {
        if (string.IsNullOrEmpty(imagePath) || !AppFiles.FileExists(imagePath) || AppFiles.GetFileInfo(imagePath).Length == 0)
        {
            return (0, 0, 0, 0);
        }

        if (!ImageHeaderReader.TryGetDimensions(imagePath, out int pixelWidth, out int pixelHeight))
        {
            Debug.WriteLine($"GetImageDimensions: could not read image header for {imagePath}");
            return (0, 0, 0, 0);
        }

        return (pixelWidth, pixelHeight, pixelWidth, pixelHeight);
    }
}

