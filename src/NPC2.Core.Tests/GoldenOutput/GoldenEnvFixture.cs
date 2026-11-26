namespace NPC2.Core.Tests.GoldenOutput;

/// <summary>
/// Builds the golden-test environment (vanilla + USSEP + AI Overhaul from mod folders) once and reuses it
/// across the 12 combo cases. Holds a skip reason instead of throwing when the local map / Skyrim install
/// is unavailable, so the whole class skips gracefully.
/// </summary>
public sealed class GoldenEnvFixture : IDisposable
{
    internal GoldenOutputConfig? Config { get; }
    internal GoldenEnvironment? Env { get; }
    public string SkipReason { get; } = string.Empty;
    private readonly string _envOutputDir;

    public GoldenEnvFixture()
    {
        _envOutputDir = Path.Combine(Path.GetTempPath(), "NpcGoldenEnv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_envOutputDir);

        if (!GoldenOutputConfig.TryLoad(out GoldenOutputConfig? config, out string? skip)) { SkipReason = skip; return; }
        Config = config;
        if (!GoldenEnvironmentBuilder.TryBuild(config!, _envOutputDir, "NPC", out GoldenEnvironment? env, out string? envSkip))
        {
            SkipReason = envSkip;
            return;
        }
        Env = env;
    }

    public bool Available => Env != null && Config != null;

    public void Dispose()
    {
        Env?.Dispose();
        try { if (Directory.Exists(_envOutputDir)) { Directory.Delete(_envOutputDir, true); } } catch { }
    }
}
