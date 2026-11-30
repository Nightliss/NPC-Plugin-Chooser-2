using NPC2.Core.Services;
using SkyRender;

namespace NPC2.Cli;

public sealed class ConsoleRenderLogger(ConsolePatchHost host) : IRenderLogger
{
    public void LogMessage(string message) => host.Log(message);

    public void LogError(string message) => host.Log($"ERROR: {message}", true);

    public void LogError(string message, Exception ex) => host.Log($"ERROR: {message}: {ExceptionLogger.GetExceptionStack(ex)}", true);
}
