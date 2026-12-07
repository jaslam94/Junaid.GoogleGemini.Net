using System.Globalization;

namespace Junaid.GoogleGemini.Net.Infrastructure.Utilities;

/// <summary>
/// Formats durations for the Google media slicing fields, <c>audioMetadata</c> and
/// <c>videoMetadata</c>. Google takes a string such as <c>"0s"</c> or <c>"12.5s"</c>.
/// </summary>
public static class GeminiDuration
{
    /// <summary>
    /// Returns the duration as Google writes it, for example <c>"12.5s"</c> or <c>"10s"</c>. The
    /// value always uses the invariant culture, so a machine set to German still sends a period and
    /// not a comma. The method does not validate the number.
    /// </summary>
    public static string FromSeconds(double seconds) =>
        seconds.ToString("0.###", CultureInfo.InvariantCulture) + "s";
}
