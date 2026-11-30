using SkiaSharp;

namespace NPC2.Core.Services;

public interface IHasMugshotImage
{
    double ImageWidth { get; set; }
    double ImageHeight { get; set; }

    int OriginalPixelWidth { get; set; }
    int OriginalPixelHeight { get; set; }

    double OriginalDipWidth { get; set; }
    double OriginalDipHeight { get; set; }
    double OriginalDipDiagonal { get; set; }

    bool HasMugshot { get; }
    bool IsVisible { get; }
    string ImagePath { get; set; }

    SKBitmap? GetSourceBitmap();

    /// <summary>Takes ownership of <paramref name="bitmap"/>; the implementer disposes it.</summary>
    void ApplyNormalizedMugshot(SKBitmap bitmap);
}
