using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace NPC2.Gui.Views;

public partial class PathRow : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<PathRow, string?>(nameof(Label));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<PathRow, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<ICommand?> BrowseCommandProperty = AvaloniaProperty.Register<PathRow, ICommand?>(nameof(BrowseCommand));

    public static readonly StyledProperty<object?> BrowseCommandParameterProperty =
        AvaloniaProperty.Register<PathRow, object?>(nameof(BrowseCommandParameter));

    public static readonly StyledProperty<string?> TipProperty = AvaloniaProperty.Register<PathRow, string?>(nameof(Tip));

    public static readonly StyledProperty<bool> IsReadOnlyProperty = AvaloniaProperty.Register<PathRow, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<bool> CommitOnLostFocusProperty = AvaloniaProperty.Register<PathRow, bool>(nameof(CommitOnLostFocus));

    public static readonly StyledProperty<string?> LabelGroupProperty = AvaloniaProperty.Register<PathRow, string?>(nameof(LabelGroup));

    public PathRow()
    {
        InitializeComponent();
        Box.TextChanged += (_, _) =>
        {
            if (!CommitOnLostFocus)
            {
                Text = Box.Text;
            }
        };
        Box.LostFocus += (_, _) => Text = Box.Text;
        Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Text = Box.Text;
            }
        };
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ICommand? BrowseCommand
    {
        get => GetValue(BrowseCommandProperty);
        set => SetValue(BrowseCommandProperty, value);
    }

    public object? BrowseCommandParameter
    {
        get => GetValue(BrowseCommandParameterProperty);
        set => SetValue(BrowseCommandParameterProperty, value);
    }

    public string? Tip
    {
        get => GetValue(TipProperty);
        set => SetValue(TipProperty, value);
    }

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public bool CommitOnLostFocus
    {
        get => GetValue(CommitOnLostFocusProperty);
        set => SetValue(CommitOnLostFocusProperty, value);
    }

    public string? LabelGroup
    {
        get => GetValue(LabelGroupProperty);
        set => SetValue(LabelGroupProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LabelProperty)
        {
            LabelText.Text = Label;
            LabelText.IsVisible = !string.IsNullOrEmpty(Label);
        }
        else if (change.Property == TextProperty)
        {
            if (Box.Text != Text)
            {
                Box.Text = Text;
            }
        }
        else if (change.Property == BrowseCommandProperty)
        {
            BrowseButton.Command = BrowseCommand;
        }
        else if (change.Property == BrowseCommandParameterProperty)
        {
            BrowseButton.CommandParameter = BrowseCommandParameter;
        }
        else if (change.Property == TipProperty)
        {
            ToolTip.SetTip(Box, Tip);
        }
        else if (change.Property == IsReadOnlyProperty)
        {
            Box.IsReadOnly = IsReadOnly;
        }
        else if (change.Property == LabelGroupProperty && ((Grid)Content!).ColumnDefinitions is { Count: > 0 } columns)
        {
            columns[0].SharedSizeGroup = LabelGroup;
        }
    }
}
