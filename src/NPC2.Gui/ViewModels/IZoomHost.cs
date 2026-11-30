using System.ComponentModel;
using System.Reactive;
using ReactiveUI;

namespace NPC2.Gui.ViewModels;

public readonly record struct ZoomLimits(double Min, double Max, double Step)
{
    public double Clamp(double value) => Math.Clamp(value, Min, Max);
}

public interface IZoomHost : INotifyPropertyChanged
{
    double ZoomLevel { get; set; }
    bool IsZoomLocked { get; set; }
    bool HasUserManuallyZoomed { get; set; }
    ZoomLimits ZoomLimits { get; }
    ReactiveCommand<Unit, Unit> ZoomInCommand { get; }
    ReactiveCommand<Unit, Unit> ZoomOutCommand { get; }
    ReactiveCommand<Unit, Unit> ResetZoomCommand { get; }
}

public static class ZoomHostExtensions
{
    public static void StepZoom(this IZoomHost host, double direction)
    {
        host.HasUserManuallyZoomed = true;
        host.ZoomLevel = host.ZoomLimits.Clamp(host.ZoomLevel + Math.Sign(direction) * host.ZoomLimits.Step);
    }

    public static (ReactiveCommand<Unit, Unit> ZoomIn, ReactiveCommand<Unit, Unit> ZoomOut, ReactiveCommand<Unit, Unit> Reset) CreateZoomCommands(
        this IZoomHost host, Action refreshSizes) =>
        (ReactiveCommand.Create(() => host.StepZoom(1)),
            ReactiveCommand.Create(() => host.StepZoom(-1)),
            ReactiveCommand.Create(() =>
            {
                host.IsZoomLocked = false;
                host.HasUserManuallyZoomed = false;
                refreshSizes();
            }));
}
