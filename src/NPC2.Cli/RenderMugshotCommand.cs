using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Mugshots;
using OpenTK.Windowing.GraphicsLibraryFramework;
using ReactiveUI.Builder;
using SkyRender;
using SkyRender.Offscreen;

namespace NPC2.Cli;

public static class RenderMugshotCommand
{
    private const string GlRequirement = "It needs a GL driver (via /run/opengl-driver, or Mesa) and an X11 display; a Wayland-only session needs XWayland.";

    // OpenTK's default GLFW error callback throws on a native thread, which aborts the process.
    private static string? ProbeGlfw()
    {
        string? error = null;
        GLFW.SetErrorCallback((_, description) => error ??= description);
        if (!GLFW.Init())
        {
            return error ?? "GLFW did not initialise";
        }

        GLFW.Terminate();
        return null;
    }

    // Synchronous until the renderer exists: GLFW must be initialised on the process's main thread.
    public static async Task<int> RunAsync(string[] args)
    {
        // The offscreen scene builder creates a ReactiveUI view model, which throws unless ReactiveUI is initialised.
        RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();
        if (!CommonOptions.TryParse(args, out RenderMugshotOptions options, out int exitCode))
        {
            return exitCode;
        }

        Settings? settings = CliSettings.TryLoad(options.SettingsPath, "render-mugshot", out string settingsPath);
        if (settings == null)
        {
            return Cli.ExitFailure;
        }

        CliSettings.ApplyOverrides(settings, options);
        ModSetting? mod = settings.ModSettings.FirstOrDefault(m => m.DisplayName == options.ModName);
        if (mod == null)
        {
            Console.Error.WriteLine($"ERROR: no mod named '{options.ModName}' in {settingsPath}; run 'npc2-cli scan' first.");
            return Cli.ExitFailure;
        }

        using var cli = CliEnvironment.Open(settings, options, settingsPath, null);
        if (cli == null)
        {
            return Cli.ExitFailure;
        }

        ConsolePatchHost host = cli.Host;
        ContainerBuilder builder = CliComposition.CreateBuilder(settings, cli.Environment, host);
        builder.AddMugshots();
        using IContainer container = builder.Build();
        container.Resolve<RenderLogGate>().Verbose = options.Verbose || settings.LogVerbose;
        string? glfwError = ProbeGlfw();
        if (glfwError != null)
        {
            host.Log($"ERROR: cannot create the OpenGL renderer: {glfwError}. {GlRequirement}", true);
            return Cli.ExitFailure;
        }

        IOffscreenRenderer renderer;
        try
        {
            renderer = container.Resolve<IOffscreenRenderer>();
        }
        catch (Exception ex)
        {
            host.Log($"ERROR: cannot create the OpenGL renderer. {GlRequirement} {ExceptionLogger.GetExceptionStack(ex)}", true);
            return Cli.ExitFailure;
        }

        await using (renderer)
        {
            string output = Path.GetFullPath(options.OutputFile);
            MugshotResult result;
            try
            {
                result = await container.Resolve<MugshotGenerator>().RenderAsync(options.Npc, mod, output, cli.Token);
            }
            catch (OperationCanceledException)
            {
                host.Log("Render was cancelled; no PNG was written.", forceLog: true);
                return Cli.ExitCancelled;
            }
            catch (Exception ex)
            {
                host.Log($"ERROR: {ex.GetType().Name} - {ExceptionLogger.GetExceptionStack(ex)}", true);
                return Cli.ExitFailure;
            }

            foreach (string warning in result.Warnings)
            {
                host.Log($"WARNING: {warning}", true);
            }

            foreach (string path in result.MissingTextures)
            {
                host.Log($"WARNING: missing texture {path}", true);
            }

            if (result.Outcome != MugshotOutcome.Rendered)
            {
                foreach (string path in result.MissingMeshes)
                {
                    host.Log($"ERROR: missing mesh {path}", true);
                }

                host.Log($"ERROR: {options.Npc} as '{mod.DisplayName}' was not rendered ({result.Outcome}); no PNG was written.", true);
                return Cli.ExitFailure;
            }

            string temp = output + ".tmp";
            try
            {
                OutputFiles.CreateDirectory(Path.GetDirectoryName(output)!);
                await OutputFiles.WriteAllBytesAsync(temp, result.Png!);
                OutputFiles.Move(temp, output, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                OutputFiles.DeleteFile(temp);
                host.Log($"ERROR: cannot write {output}: {ex.Message}", true);
                return Cli.ExitFailure;
            }

            host.Log($"Rendered {options.Npc} as '{mod.DisplayName}': {result.Png!.Length} bytes, {result.MissingTextures.Count} missing texture(s), {host.ErrorCount} error(s), {host.WarningCount} warning(s). Wrote {output}.", forceLog: true);
            return host.ErrorCount > 0 || (options.Strict && host.WarningCount > 0) ? Cli.ExitFailure : Cli.ExitOk;
        }
    }
}
