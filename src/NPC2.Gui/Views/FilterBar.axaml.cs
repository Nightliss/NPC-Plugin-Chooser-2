using Avalonia;
using Avalonia.Controls;
using Avalonia.Metadata;

namespace NPC2.Gui.Views;

public partial class FilterBar : UserControl
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<FilterBar, string?>(nameof(Text), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<object?> ExtrasProperty = AvaloniaProperty.Register<FilterBar, object?>(nameof(Extras));

    public FilterBar()
    {
        InitializeComponent();
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    [Content]
    public object? Extras
    {
        get => GetValue(ExtrasProperty);
        set => SetValue(ExtrasProperty, value);
    }
}
