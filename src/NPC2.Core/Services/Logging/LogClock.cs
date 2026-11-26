using System.Globalization;

namespace NPC2.Core.Services.Logging;

internal static class LogClock
{
    public static string Time() => DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    public static string Stamp() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string StampMs() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
}
