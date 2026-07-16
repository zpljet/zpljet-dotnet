using System;
using System.Text.Json;

namespace ZplJet
{
    /// <summary>Base class for every exception thrown by this SDK.</summary>
    public class ZplJetException : Exception
    {
        /// <summary>Creates the exception with a message.</summary>
        public ZplJetException(string message) : base(message) { }

        /// <summary>Creates the exception with a message and inner cause.</summary>
        public ZplJetException(string message, Exception? innerException)
            : base(message, innerException) { }
    }

    /// <summary>
    /// The request never produced a usable API response — DNS failure,
    /// connection reset, TLS error, etc. Automatically retried before being
    /// thrown.
    /// </summary>
    public class ApiConnectionException : ZplJetException
    {
        /// <summary>Creates the exception with a message and inner cause.</summary>
        public ApiConnectionException(string message, Exception? innerException = null)
            : base(message, innerException) { }
    }

    /// <summary>A single attempt exceeded the configured timeout.</summary>
    public sealed class ApiTimeoutException : ApiConnectionException
    {
        /// <summary>Creates the exception with a message.</summary>
        public ApiTimeoutException(string message) : base(message) { }
    }

    /// <summary>
    /// An HTTP error response from the API. Every error body has the shape
    /// <c>{ "error": { "code", "message", …context, "docUrl" } }</c>; the SDK
    /// maps each stable <c>error.code</c> to a dedicated subclass so you can
    /// branch with <c>catch</c> clauses instead of string comparison.
    /// </summary>
    public class ApiException : ZplJetException
    {
        internal ApiException(int status, string message, JsonElement raw) : base(message)
        {
            Status = status;
            Raw = raw;
            Code = GetString(raw, "code");
            DocUrl = GetString(raw, "docUrl");
        }

        /// <summary>HTTP status code.</summary>
        public int Status { get; }

        /// <summary>Stable machine-readable code — safe to branch on.</summary>
        public string? Code { get; }

        /// <summary>Link to the docs entry for this code.</summary>
        public string? DocUrl { get; }

        /// <summary>The raw parsed <c>error</c> object, including any context fields.</summary>
        public JsonElement Raw { get; }

        /// <summary>Builds the most specific exception subclass for a response.</summary>
        internal static ApiException From(int status, JsonElement raw)
        {
            string message = GetString(raw, "message")
                ?? $"HTTP {status} error from the ZPLJet API";
            switch (GetString(raw, "code"))
            {
                case "invalid_request":
                    return new BadRequestException(status, message, raw);
                case "missing_api_key":
                case "invalid_api_key":
                    return new AuthenticationException(status, message, raw);
                case "payload_too_large":
                    return new PayloadTooLargeException(status, message, raw);
                case "quota_exceeded":
                    return new QuotaExceededException(status, message, raw);
                case "hosting_not_allowed":
                case "no_retention_enforced":
                    return new PermissionDeniedException(status, message, raw);
                case "rate_limit_exceeded":
                    return new RateLimitException(status, message, raw);
                case "conversion_failed":
                    return new ConversionFailedException(status, message, raw);
                case "service_unavailable":
                    return new ServiceUnavailableException(status, message, raw);
                default:
                    return new ApiException(status, message, raw);
            }
        }

        private protected static string? GetString(JsonElement raw, string name) =>
            raw.ValueKind == JsonValueKind.Object
            && raw.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private protected static int? GetInt(JsonElement raw, string name) =>
            raw.ValueKind == JsonValueKind.Object
            && raw.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int parsed)
                ? parsed
                : (int?)null;

        private protected static double? GetNumber(JsonElement raw, string name) =>
            raw.ValueKind == JsonValueKind.Object
            && raw.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
                ? value.GetDouble()
                : (double?)null;
    }

    /// <summary>
    /// 400 <c>invalid_request</c> — the request body failed validation. The
    /// message is <c>"&lt;param&gt;: &lt;problem&gt;"</c>; <see cref="Param"/>
    /// names the offending field.
    /// </summary>
    public sealed class BadRequestException : ApiException
    {
        internal BadRequestException(int status, string message, JsonElement raw)
            : base(status, message, raw)
        {
            Param = GetString(raw, "param");
        }

        /// <summary>Dot-path of the invalid field, e.g. <c>"zpl"</c> or <c>"dpmm"</c>.</summary>
        public string? Param { get; }
    }

    /// <summary>
    /// 401 <c>missing_api_key</c> / <c>invalid_api_key</c> — check the
    /// <c>X-API-Key</c> value.
    /// </summary>
    public sealed class AuthenticationException : ApiException
    {
        internal AuthenticationException(int status, string message, JsonElement raw)
            : base(status, message, raw) { }
    }

    /// <summary>413 <c>payload_too_large</c> — request body exceeded the API limit.</summary>
    public sealed class PayloadTooLargeException : ApiException
    {
        internal PayloadTooLargeException(int status, string message, JsonElement raw)
            : base(status, message, raw) { }
    }

    /// <summary>402 <c>quota_exceeded</c> — the monthly conversion quota is used up.</summary>
    public sealed class QuotaExceededException : ApiException
    {
        internal QuotaExceededException(int status, string message, JsonElement raw)
            : base(status, message, raw)
        {
            Plan = GetString(raw, "plan");
            Quota = GetInt(raw, "quota");
            Used = GetInt(raw, "used");
            ResetsAt = GetString(raw, "resetsAt");
        }

        /// <summary>Plan id the account is on (e.g. <c>"free"</c>).</summary>
        public string? Plan { get; }

        /// <summary>Monthly quota for that plan.</summary>
        public int? Quota { get; }

        /// <summary>Conversions used so far this month.</summary>
        public int? Used { get; }

        /// <summary>ISO 8601 UTC timestamp — when the quota resets.</summary>
        public string? ResetsAt { get; }
    }

    /// <summary>
    /// 403 <c>hosting_not_allowed</c> / <c>no_retention_enforced</c> — hosted
    /// URLs are not permitted for this account. Use
    /// <see cref="ZplJetClient.ConvertAsync"/> instead, or change the
    /// plan/setting in the dashboard. Branch on <see cref="ApiException.Code"/>
    /// to tell the two apart.
    /// </summary>
    public sealed class PermissionDeniedException : ApiException
    {
        internal PermissionDeniedException(int status, string message, JsonElement raw)
            : base(status, message, raw) { }
    }

    /// <summary>
    /// 429 <c>rate_limit_exceeded</c> — too many requests for this API key.
    /// The SDK retries these automatically (honoring <see cref="RetryAfter"/>)
    /// before throwing.
    /// </summary>
    public sealed class RateLimitException : ApiException
    {
        internal RateLimitException(int status, string message, JsonElement raw)
            : base(status, message, raw)
        {
            double? seconds = GetNumber(raw, "retryAfter");
            RetryAfter = seconds.HasValue ? TimeSpan.FromSeconds(seconds.Value) : (TimeSpan?)null;
            RetryAt = GetString(raw, "retryAt");
        }

        /// <summary>How long to wait before retrying.</summary>
        public TimeSpan? RetryAfter { get; }

        /// <summary>ISO 8601 UTC timestamp — when to retry.</summary>
        public string? RetryAt { get; }
    }

    /// <summary>
    /// 502 <c>conversion_failed</c> — the rendering engine could not process
    /// the ZPL. Usually malformed or unsupported commands; not retried
    /// automatically.
    /// </summary>
    public sealed class ConversionFailedException : ApiException
    {
        internal ConversionFailedException(int status, string message, JsonElement raw)
            : base(status, message, raw)
        {
            ConversionId = GetString(raw, "conversionId");
        }

        /// <summary>Id of the failed attempt — quote it when contacting support.</summary>
        public string? ConversionId { get; }
    }

    /// <summary>
    /// 503 <c>service_unavailable</c> — render engine temporarily unavailable;
    /// the request was not charged against quota. Retry after the retry-after
    /// interval.
    /// </summary>
    public sealed class ServiceUnavailableException : ApiException
    {
        internal ServiceUnavailableException(int status, string message, JsonElement raw)
            : base(status, message, raw)
        {
            double? seconds = GetNumber(raw, "retryAfter");
            RetryAfter = seconds.HasValue ? TimeSpan.FromSeconds(seconds.Value) : (TimeSpan?)null;
        }

        /// <summary>How long to wait before retrying.</summary>
        public TimeSpan? RetryAfter { get; }
    }
}
