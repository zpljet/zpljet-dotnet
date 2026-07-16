using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ZplJet
{
    /// <summary>Thread-safe ZPLJet API client with automatic retries.</summary>
    public sealed class ZplJetClient : IDisposable
    {
        /// <summary>SDK version.</summary>
        public const string Version = "1.0.0";

        internal const int MaxRetryDelaySeconds = 30;
        private static readonly TimeSpan MaxRetryDelay =
            TimeSpan.FromSeconds(MaxRetryDelaySeconds);
        private static readonly TimeSpan BaseRetryDelay = TimeSpan.FromMilliseconds(500);
        private const int MaxRetriesCap = 10;
        private static readonly Random Jitter = new Random();

        private readonly HttpClient _http;
        private readonly string _apiKey;

        /// <summary>API origin requests are sent to.</summary>
        public string BaseUrl { get; }

        /// <summary>Default per-attempt timeout.</summary>
        public TimeSpan Timeout { get; }

        /// <summary>Default max automatic retries per request.</summary>
        public int MaxRetries { get; }

        /// <summary>Creates a client with default options.</summary>
        /// <param name="apiKey">Your ZPLJet API key (<c>zpl_…</c>).</param>
        public ZplJetClient(string apiKey)
            : this(new ZplJetClientOptions { ApiKey = apiKey }) { }

        /// <summary>Creates a client with the given options.</summary>
        public ZplJetClient(ZplJetClientOptions options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }
            if (string.IsNullOrWhiteSpace(options.ApiKey))
            {
                throw new ZplJetException(
                    "Missing API key. Set ZplJetClientOptions.ApiKey ('zpl_…') — " +
                    "create one at https://zpljet.com/dashboard.");
            }

            _apiKey = options.ApiKey.Trim();
            BaseUrl = options.BaseUrl.TrimEnd('/');
            AssertSecureBaseUrl(BaseUrl, options.AllowInsecureHttp);
            if (options.Timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options), "Timeout must be greater than zero.");
            }
            if (options.MaxRetries < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options), "MaxRetries must be greater than or equal to zero.");
            }
            Timeout = options.Timeout;
            MaxRetries = Math.Min(options.MaxRetries, MaxRetriesCap);
            HttpMessageHandler handler = options.HttpMessageHandler
                ?? new HttpClientHandler();
            if (handler is HttpClientHandler primaryHandler)
            {
                primaryHandler.AllowAutoRedirect = false;
            }
            _http = new HttpClient(
                handler,
                disposeHandler: options.HttpMessageHandler is null)
            {
                Timeout = System.Threading.Timeout.InfiniteTimeSpan
            };
        }

        /// <summary>Converts ZPL to PDF or PNG bytes.</summary>
        /// <exception cref="BadRequestException">the ZPL or parameters failed validation (400)</exception>
        /// <exception cref="AuthenticationException">missing or invalid API key (401)</exception>
        /// <exception cref="QuotaExceededException">monthly quota used up (402)</exception>
        /// <exception cref="RateLimitException">rate limit exceeded, after retries (429)</exception>
        /// <exception cref="ConversionFailedException">the engine could not render the ZPL (502)</exception>
        /// <exception cref="ServiceUnavailableException">render engine temporarily unavailable, after retries (503)</exception>
        /// <exception cref="ApiConnectionException">network failure or timeout, after retries</exception>
        public async Task<LabelData> ConvertAsync(
            ConvertRequest request,
            CancellationToken cancellationToken = default)
        {
            using (HttpResponseMessage response = await SendWithRetriesAsync(
                request, output: null, cancellationToken).ConfigureAwait(false))
            {
                byte[] data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                string contentType =
                    response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
                string id = response.Headers.TryGetValues("X-Conversion-Id", out var values)
                    ? string.Join("", values)
                    : "";
                return new LabelData(data, contentType, id);
            }
        }

        /// <summary>Converts and hosts ZPL, then returns its public URL.</summary>
        /// <exception cref="PermissionDeniedException">hosting not allowed for this account (403)</exception>
        /// <inheritdoc cref="ConvertAsync" path="/exception"/>
        public async Task<HostedLabel> ConvertToUrlAsync(
            ConvertRequest request,
            CancellationToken cancellationToken = default)
        {
            using (HttpResponseMessage response = await SendWithRetriesAsync(
                request, output: "url", cancellationToken).ConfigureAwait(false))
            {
                byte[] body = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                return ParseHostedLabel(body);
            }
        }

        private static HostedLabel ParseHostedLabel(byte[] body)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement root = document.RootElement;
                int pages = RequiredPositiveInt(root, "pages");
                int retentionDays = RequiredPositiveInt(root, "retentionDays");
                return new HostedLabel(
                    RequiredString(root, "id"),
                    RequiredString(root, "url"),
                    pages,
                    retentionDays,
                    RequiredDate(root, "expiresAt"));
            }
            catch (JsonException exception)
            {
                throw new ZplJetException(
                    "Invalid JSON in successful API response.", exception);
            }
        }

        private static string RequiredString(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement value)
                || value.ValueKind != JsonValueKind.String
                || string.IsNullOrEmpty(value.GetString()))
            {
                throw new ZplJetException(
                    $"Invalid {name} in successful API response.");
            }
            return value.GetString()!;
        }

        private static int RequiredPositiveInt(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement value)
                || !value.TryGetInt32(out int result)
                || result < 1)
            {
                throw new ZplJetException(
                    $"Invalid {name} in successful API response.");
            }
            return result;
        }

        private static DateTimeOffset RequiredDate(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement value)
                || !value.TryGetDateTimeOffset(out DateTimeOffset result))
            {
                throw new ZplJetException(
                    $"Invalid {name} in successful API response.");
            }
            return result;
        }

        private async Task<HttpResponseMessage> SendWithRetriesAsync(
            ConvertRequest request,
            string? output,
            CancellationToken cancellationToken)
        {
            if (request is null)
            {
                throw new ArgumentNullException(nameof(request));
            }
            byte[] payload = SerializeBody(request, output);
            return await SendRawWithRetriesAsync(
                "/v1/convert", payload, cancellationToken).ConfigureAwait(false);
        }

        private async Task<HttpResponseMessage> SendRawWithRetriesAsync(
            string path,
            byte[] payload,
            CancellationToken cancellationToken)
        {
            for (int attempt = 0; ; attempt++)
            {
                ZplJetException error;
                TimeSpan? serverRetryAfter = null;

                try
                {
                    HttpResponseMessage response =
                        await SendOnceAsync(path, payload, cancellationToken).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        return response;
                    }
                    using (response)
                    {
                        byte[] body = await response.Content.ReadAsByteArrayAsync()
                            .ConfigureAwait(false);
                        ApiException apiError =
                            ApiException.From((int)response.StatusCode, ParseErrorBody(body));
                        serverRetryAfter =
                            (apiError as RateLimitException)?.RetryAfter
                            ?? (apiError as ServiceUnavailableException)?.RetryAfter
                            ?? RetryAfterFromHeader(response.Headers.RetryAfter);
                        error = apiError;
                    }
                }
                catch (ApiConnectionException exc)
                {
                    error = exc;
                }

                if (attempt >= MaxRetries || !IsRetryable(error))
                {
                    throw error;
                }
                await Task.Delay(RetryDelay(serverRetryAfter, attempt), cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        private async Task<HttpResponseMessage> SendOnceAsync(
            string path,
            byte[] payload,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutCts.CancelAfter(Timeout);
                var message = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path);
                message.Headers.TryAddWithoutValidation("X-API-Key", _apiKey);
                message.Headers.TryAddWithoutValidation("User-Agent", "zpljet-dotnet/" + Version);
                var content = new ByteArrayContent(payload);
                content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
                message.Content = content;

                try
                {
                    return await _http
                        .SendAsync(message, HttpCompletionOption.ResponseContentRead, timeoutCts.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    throw new ApiTimeoutException(
                        $"Request to {BaseUrl}/v1/convert timed out after {Timeout.TotalSeconds:0.#}s");
                }
                catch (HttpRequestException exc)
                {
                    throw new ApiConnectionException(
                        $"Request to {BaseUrl}/v1/convert failed: {exc.Message}", exc);
                }
            }
        }

        private static byte[] SerializeBody(ConvertRequest request, string? output)
        {
            using (var buffer = new MemoryStream())
            {
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    writer.WriteString("zpl", request.Zpl);
                    if (request.Dpmm.HasValue)
                    {
                        writer.WriteNumber("dpmm", (int)request.Dpmm.Value);
                    }
                    if (request.WidthMm.HasValue)
                    {
                        writer.WriteNumber("widthMm", request.WidthMm.Value);
                    }
                    if (request.HeightMm.HasValue)
                    {
                        writer.WriteNumber("heightMm", request.HeightMm.Value);
                    }
                    if (request.Format.HasValue)
                    {
                        writer.WriteString(
                            "format", request.Format.Value == LabelFormat.Png ? "png" : "pdf");
                    }
                    if (output != null)
                    {
                        writer.WriteString("output", output);
                    }
                    writer.WriteEndObject();
                }
                return buffer.ToArray();
            }
        }

        private static JsonElement ParseErrorBody(byte[] body)
        {
            try
            {
                using (JsonDocument document = JsonDocument.Parse(body))
                {
                    if (document.RootElement.ValueKind == JsonValueKind.Object
                        && document.RootElement.TryGetProperty("error", out JsonElement error)
                        && error.ValueKind == JsonValueKind.Object)
                    {
                        return error.Clone();
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore unstructured error bodies.
            }
            using (JsonDocument empty = JsonDocument.Parse("{}"))
            {
                return empty.RootElement.Clone();
            }
        }

        private static bool IsRetryable(ZplJetException error)
        {
            if (error is ApiConnectionException)
            {
                return true;
            }
            var apiError = (ApiException)error;
            if (apiError.Status == 429)
            {
                return true;
            }
            return apiError.Status >= 500 && apiError.Code != "conversion_failed";
        }

        private static TimeSpan RetryDelay(TimeSpan? serverRetryAfter, int attempt)
        {
            if (serverRetryAfter.HasValue)
            {
                TimeSpan delay = serverRetryAfter.Value;
                if (delay < TimeSpan.Zero)
                {
                    return TimeSpan.Zero;
                }
                return delay < MaxRetryDelay ? delay : MaxRetryDelay;
            }
            double backoffMs = BaseRetryDelay.TotalMilliseconds * Math.Pow(2, attempt);
            double jitterMs;
            lock (Jitter)
            {
                jitterMs = backoffMs * 0.25 * Jitter.NextDouble();
            }
            double delayMs = Math.Min(backoffMs + jitterMs, MaxRetryDelay.TotalMilliseconds);
            return TimeSpan.FromMilliseconds(delayMs);
        }

        private static TimeSpan? RetryAfterFromHeader(
            System.Net.Http.Headers.RetryConditionHeaderValue? header)
        {
            if (header is null)
            {
                return null;
            }
            if (header.Delta.HasValue)
            {
                return header.Delta.Value;
            }
            if (header.Date.HasValue)
            {
                TimeSpan until = header.Date.Value - DateTimeOffset.UtcNow;
                return until > TimeSpan.Zero ? until : TimeSpan.Zero;
            }
            return null;
        }

        private static void AssertSecureBaseUrl(string baseUrl, bool allowInsecureHttp)
        {
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri))
            {
                throw new ZplJetException($"Invalid BaseUrl: {baseUrl}");
            }
            if (uri.Scheme == Uri.UriSchemeHttps)
            {
                return;
            }
            if (uri.Scheme == Uri.UriSchemeHttp)
            {
                bool loopback = uri.IsLoopback
                    || uri.Host == "localhost"
                    || uri.Host == "127.0.0.1"
                    || uri.Host == "::1";
                if (allowInsecureHttp || loopback)
                {
                    return;
                }
                throw new ZplJetException(
                    $"Refusing to send your API key over plaintext http:// to {uri.Host}. " +
                    "Use https, or set ZplJetClientOptions.AllowInsecureHttp = true for local/testing.");
            }
            throw new ZplJetException($"Unsupported BaseUrl scheme: {uri.Scheme}");
        }

        /// <summary>Disposes the SDK's <see cref="HttpClient"/>.</summary>
        public void Dispose()
        {
            _http.Dispose();
        }
    }
}
