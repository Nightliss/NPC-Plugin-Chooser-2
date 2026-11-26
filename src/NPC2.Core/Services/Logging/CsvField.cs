using System.Buffers;

namespace NPC2.Core.Services.Logging;

internal static class CsvField
{
    private static readonly SearchValues<char> SpecialChars = SearchValues.Create(",\"\n\r");

    public static string Escape(string? field)
    {
        field ??= string.Empty;
        return field.AsSpan().IndexOfAny(SpecialChars) >= 0
            ? "\"" + field.Replace("\"", "\"\"") + "\""
            : field;
    }
}
