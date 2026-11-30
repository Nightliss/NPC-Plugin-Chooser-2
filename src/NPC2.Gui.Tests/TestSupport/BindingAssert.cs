using Avalonia.Logging;
using FluentAssertions;

namespace NPC2.Gui.Tests.TestSupport;

internal static class BindingAssert
{
    public static void AssertNoBindingErrors(Action open)
    {
        var sink = new BindingErrorSink();
        ILogSink? previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            open();
        }
        finally
        {
            Logger.Sink = previous;
        }

        sink.Messages.Should().BeEmpty();
    }

    private sealed class BindingErrorSink : ILogSink
    {
        public List<string> Messages { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Messages.Add(messageTemplate);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
            Messages.Add($"{messageTemplate} | {string.Join(", ", propertyValues)}");
    }
}
