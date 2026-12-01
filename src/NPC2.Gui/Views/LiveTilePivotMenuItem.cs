using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public sealed class LiveTilePivotMenuItem : MenuItem
{
    public static readonly StyledProperty<LiveTileCameraSyncGroup?> GroupProperty =
        AvaloniaProperty.Register<LiveTilePivotMenuItem, LiveTileCameraSyncGroup?>(nameof(Group));

    public LiveTilePivotMenuItem()
    {
        ToolTip.SetTip(this, "How Lock 3D View moves the other live tiles. Own center: each tile turns around the center of its own mugshot framing, so every face stays in frame. Shared pivot: all tiles use the moved tile's exact camera, showing true relative heights.");
    }

    public LiveTileCameraSyncGroup? Group
    {
        get => GetValue(GroupProperty);
        set => SetValue(GroupProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(MenuItem);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != GroupProperty)
        {
            return;
        }

        if (Group is { } group)
        {
            Bind(HeaderProperty, new Binding(nameof(LiveTileCameraSyncGroup.TogglePivotHeader)) { Source = group });
            Command = group.TogglePivotCommand;
        }
        else
        {
            Command = null;
        }
    }
}
