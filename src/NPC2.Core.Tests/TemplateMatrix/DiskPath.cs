using NPC2.Core.Services;

namespace NPC2.Core.Tests.TemplateMatrix;

internal static class DiskPath
{
    public static string Combine(string root, string gamePath) =>
        GamePath.Combine(root, gamePath) ?? throw new ArgumentException($"Not a safe game path: {gamePath}", nameof(gamePath));
}
