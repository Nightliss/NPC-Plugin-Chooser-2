using Avalonia;
using Avalonia.Controls;

namespace NPC2.Gui.Views;

public class ZeroDesiredSizeDecorator : Decorator
{
    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(availableSize);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
