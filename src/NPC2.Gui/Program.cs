using Avalonia;
using ReactiveUI.Avalonia;

namespace NPC2.Gui;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .UseReactiveUI(builder => builder.WithViewsFromAssembly(typeof(Program).Assembly));
    }
}
