using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using Splat;

namespace NPC2.Gui.Views;

public static class ZoomSizing
{
    public static bool VisibleWithDiagonal(IHasMugshotImage image) => image.IsVisible && image.OriginalDipDiagonal > 0;

    public static bool DiagonalOnly(IHasMugshotImage image) => image.OriginalDipDiagonal > 0;

    public static bool VisibleWithDiagonalAndPath(IHasMugshotImage image) =>
        VisibleWithDiagonal(image) && !string.IsNullOrEmpty(image.ImagePath);

    public static void ScaleDirectly<T>(IReadOnlyCollection<T> images, double zoomLevel, Func<IHasMugshotImage, bool>? sizable = null, bool zeroOthers = true)
        where T : IHasMugshotImage
    {
        sizable ??= VisibleWithDiagonal;
        var sized = images.Where(i => sizable(i)).ToList();
        double averageDiagonal = sized.Count == 0 ? 0 : sized.Average(i => i.OriginalDipDiagonal);
        double zoom = zoomLevel / 100.0;
        foreach (T image in images)
        {
            if (sizable(image))
            {
                double scale = averageDiagonal / image.OriginalDipDiagonal * zoom;
                image.ImageWidth = image.OriginalDipWidth * scale;
                image.ImageHeight = image.OriginalDipHeight * scale;
            }
            else if (zeroOthers)
            {
                image.ImageWidth = 0;
                image.ImageHeight = 0;
            }
        }
    }

    public static void Zero<T>(IEnumerable<T> images)
        where T : IHasMugshotImage
    {
        foreach (T image in images)
        {
            image.ImageWidth = 0;
            image.ImageHeight = 0;
        }
    }

    public static void Fit(IZoomHost host, Func<ImagePacker, double> fit)
    {
        ImagePacker packer = Locator.Current.GetService<ImagePacker>()
            ?? throw new InvalidOperationException("ImagePacker is not registered.");
        double scale = fit(packer);
        if (double.IsFinite(scale) && scale > 0)
        {
            host.ZoomLevel = host.ZoomLimits.Clamp(scale * 100.0);
        }
    }
}
