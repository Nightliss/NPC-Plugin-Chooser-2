using Avalonia.Controls;
using Avalonia.Layout;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public sealed class PlaceholderView<TViewModel> : ReactiveUserControl<TViewModel>
    where TViewModel : class
{
    public PlaceholderView()
    {
        Content = new TextBlock
        {
            Text = $"{typeof(TViewModel).Name.Replace("ViewModel", string.Empty)}: view not ported yet",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.6,
        };
    }
}
