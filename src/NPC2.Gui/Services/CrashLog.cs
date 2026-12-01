using Avalonia.Threading;
using NPC2.Core.Services;

namespace NPC2.Gui.Services;

internal static class CrashLog
{
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("AppDomain.UnhandledException", e.ExceptionObject as Exception);
        Dispatcher.UIThread.UnhandledException += (_, e) => Write("Dispatcher.UIThread.UnhandledException", e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Write("TaskScheduler.UnobservedTaskException", e.Exception);
    }

    public static void Write(string source, Exception? ex)
    {
        string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {source}:{Environment.NewLine}" +
                       $"{(ex == null ? "(no exception)" : ExceptionLogger.GetExceptionStack(ex))}{Environment.NewLine}{Environment.NewLine}";
        // The unhandled-exception handlers call this, so a logging failure must never raise a second exception.
        try
        {
            Console.Error.Write(entry);
            AppFiles.AppendAllText(AppData.Combine("CrashLog.txt"), entry);
        }
        catch (Exception)
        {
            return;
        }
    }
}
