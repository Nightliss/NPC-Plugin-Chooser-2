using Avalonia.Threading;
using SkyRender;

namespace NPC2.Gui.Services;

public sealed class AvaloniaRenderThreadMarshaller : IRenderThreadMarshaller
{
    public void Invoke(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.UIThread.Invoke(action);
    }
}
