using Avalonia;
using Avalonia.OpenGL;
using NPC2.Core.Services;
using ReactiveUI.Avalonia;

namespace NPC2.Gui;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppData.Directory = AppData.DefaultDirectory;
        AppFiles.CreateDirectory(AppData.Directory);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        GlVersion[] gl33 = [new GlVersion(GlProfileType.OpenGL, 3, 3)];
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            // Mesa-only machines (llvmpipe) are on the GLX blacklist; the 3D views need GL there too.
            .With(new X11PlatformOptions { GlProfiles = gl33, GlxRendererBlacklist = [], UseDBusMenu = false })
            .UseReactiveUI(_ => { });
    }
}
