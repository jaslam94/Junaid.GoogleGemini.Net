using System.Runtime.InteropServices;

namespace Junaid.GoogleGemini.Net.Infrastructure;

/// <summary>
/// Adds the correlation id to a request, except in a browser, and keeps the id on the request for
/// the failure log.
/// </summary>
/// <remarks>
/// A browser sends a CORS preflight for a custom header. Google answers that preflight with HTTP 403
/// when it asks for <c>x-correlation-id</c>, and the browser then blocks the call. The library now
/// leaves the header off in a browser. The id still exists as a local value and still goes into
/// logs and error handling. On 2026-12-14 a preflight from the origin
/// https://jaslam94.github.io returned 200 without x-correlation-id and 403 with it.
/// </remarks>
internal static class CorrelationHeader
{
    /// <summary>The header name that the library sent before 6.13.3.</summary>
    internal const string Name = "X-Correlation-ID";

    /// <summary>The request option that keeps the id when the header cannot be sent.</summary>
    internal const string OptionName = "Junaid.GoogleGemini.Net.CorrelationId";

    /// <summary>
    /// True in a browser. <c>OperatingSystem.IsBrowser()</c> does not exist on netstandard2.0, and
    /// this is the check that method makes. Compute it once.
    /// </summary>
    internal static readonly bool IsBrowser =
        RuntimeInformation.IsOSPlatform(OSPlatform.Create("BROWSER"));

#if NET8_0_OR_GREATER
    private static readonly HttpRequestOptionsKey<string> OptionKey = new(OptionName);
#endif

    /// <summary>Adds the id to the request. A browser does not get the header.</summary>
    internal static void Apply(HttpRequestMessage request, string correlationId)
        => Apply(request, correlationId, IsBrowser);

    /// <summary>Adds the id to the request, except when <paramref name="isBrowser"/> is true.</summary>
    /// <remarks>The flag is a test seam. Production code reads <see cref="IsBrowser"/>.</remarks>
    internal static void Apply(HttpRequestMessage request, string correlationId, bool isBrowser)
    {
        // Keep the id on the request. GeminiAuthHandler reads it for its failure log line, and in a
        // browser there is no header to read.
#if NET8_0_OR_GREATER
        request.Options.Set(OptionKey, correlationId);
#else
        request.Properties[OptionName] = correlationId;
#endif

        if (!isBrowser)
        {
            request.Headers.TryAddWithoutValidation(Name, correlationId);
        }
    }

    /// <summary>Reads the id that <see cref="Apply(HttpRequestMessage, string)"/> stored on the request, or null.</summary>
    internal static string? Read(HttpRequestMessage request)
    {
#if NET8_0_OR_GREATER
        return request.Options.TryGetValue(OptionKey, out var id) ? id : null;
#else
        return request.Properties.TryGetValue(OptionName, out var value) ? value as string : null;
#endif
    }
}
