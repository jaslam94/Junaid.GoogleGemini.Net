namespace Junaid.GoogleGemini.Net.Infrastructure
{
    /// <summary>
    /// A minimal retry <see cref="DelegatingHandler"/> used on <c>netstandard2.0</c>, where
    /// Microsoft.Extensions.Http.Resilience isn't available. Retries transient failures (HTTP 408,
    /// 429, 5xx, and <see cref="HttpRequestException"/>) with exponential backoff and equal jitter.
    /// </summary>
    /// <remarks>
    /// Re-sending the same request is safe here because the client always uses buffered content
    /// (<see cref="StringContent"/>/<see cref="ByteArrayContent"/>): inner handlers re-read it each
    /// attempt, and disposal only happens once the outer <see cref="HttpClient"/> call completes.
    /// On net8+ the standard resilience handler is used instead (see GeminiExtensions).
    /// </remarks>
    internal sealed class GeminiRetryHandler : DelegatingHandler
    {
        private static readonly Random SharedRandom = new();

        private readonly int _maxRetries;
        private readonly TimeSpan _baseDelay;
        private readonly Func<double> _random;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;

        public GeminiRetryHandler(int maxRetries, TimeSpan baseDelay)
            : this(maxRetries, baseDelay, NextRandom, (delay, token) => Task.Delay(delay, token))
        {
        }

        /// <summary>
        /// Test seam. The public constructor supplies a shared random source and <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
        /// </summary>
        internal GeminiRetryHandler(
            int maxRetries,
            TimeSpan baseDelay,
            Func<double> random,
            Func<TimeSpan, CancellationToken, Task> delay)
        {
            _maxRetries = Math.Max(0, maxRetries);
            _baseDelay = baseDelay <= TimeSpan.Zero ? TimeSpan.FromSeconds(1) : baseDelay;
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _delay = delay ?? throw new ArgumentNullException(nameof(delay));
        }

        private static double NextRandom()
        {
            // Random is not thread-safe. The handler is shared by one HttpClient pipeline, which can
            // send several requests at once.
            lock (SharedRandom)
            {
                return SharedRandom.NextDouble();
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                    if (attempt >= _maxRetries || !IsTransient(response.StatusCode))
                    {
                        return response;
                    }
                    response.Dispose(); // discard the transient response before retrying
                }
                catch (HttpRequestException) when (attempt < _maxRetries)
                {
                    // fall through to backoff and retry
                }

                // Equal jitter: wait half of the backoff, plus a random amount up to the other half.
                // The maximum stays the same as the old fixed delay.
                var backoffMs = _baseDelay.TotalMilliseconds * Math.Pow(2, attempt);
                var delayMs = (backoffMs / 2) + (_random() * (backoffMs / 2));
                await _delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
            }
        }

        private static bool IsTransient(System.Net.HttpStatusCode statusCode)
        {
            var code = (int)statusCode;
            return code == 408 || code == 429 || code >= 500;
        }
    }
}
