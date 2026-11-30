using Xunit;

namespace NPC2.Gui.Tests.TestSupport;

/// <summary>Serialises tests that touch process-global state (static logger, ReactiveUI schedulers, fixed-path writers).</summary>
[CollectionDefinition(Name)]
public sealed class StaticStateGroup
{
    public const string Name = "StaticState";
}
