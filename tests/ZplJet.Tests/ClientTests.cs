using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Xunit;

namespace ZplJet.Tests;

public class ClientTests
{
    private const string Zpl = "^XA^FO50,50^A0N,50,50^FDHello^FS^XZ";

    private static ZplJetClient MakeClient(FakeHandler handler, int maxRetries = 0) =>
        new(new ZplJetClientOptions
        {
            ApiKey = "zpl_test",
            MaxRetries = maxRetries,
            HttpMessageHandler = handler,
        });

    // --- constructor ---

    [Fact]
    public void RequiresAnApiKey()
    {
        var exception = Assert.Throws<ZplJetException>(
            () => new ZplJetClient(new ZplJetClientOptions { ApiKey = "  " }));
        Assert.Contains("Missing API key", exception.Message);
    }

    [Fact]
    public void AppliesDefaults()
    {
        using var client = new ZplJetClient("zpl_test");
        Assert.Equal("https://api.zpljet.com", client.BaseUrl);
        Assert.Equal(TimeSpan.FromSeconds(60), client.Timeout);
        Assert.Equal(2, client.MaxRetries);
    }

    [Fact]
    public void StripsTrailingSlashesFromBaseUrl()
    {
        using var client = new ZplJetClient(new ZplJetClientOptions
        {
            ApiKey = "zpl_test",
            BaseUrl = "http://localhost:3000//",
        });
        Assert.Equal("http://localhost:3000", client.BaseUrl);
    }

    [Fact]
    public void ValidatesAndCapsMaxRetries()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ZplJetClient(new ZplJetClientOptions
            {
                ApiKey = "zpl_test",
                MaxRetries = -1,
            }));

        using var client = new ZplJetClient(new ZplJetClientOptions
        {
            ApiKey = "zpl_test",
            MaxRetries = 99,
        });
        Assert.Equal(10, client.MaxRetries);
    }

    [Fact]
    public void RequiresPositiveTimeout()
    {
        foreach (TimeSpan timeout in new[] { TimeSpan.Zero, TimeSpan.FromTicks(-1) })
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new ZplJetClient(new ZplJetClientOptions
                {
                    ApiKey = "zpl_test",
                    Timeout = timeout,
                }));
        }
    }

    [Fact]
    public void RejectsInsecureRemoteBaseUrl()
    {
        Assert.Throws<ZplJetException>(
            () => new ZplJetClient(new ZplJetClientOptions
            {
                ApiKey = "zpl_test",
                BaseUrl = "http://api.example.com",
            }));
    }

    [Fact]
    public void DisablesRedirectsOnAStandardCustomHandler()
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = true };
        using var client = new ZplJetClient(new ZplJetClientOptions
        {
            ApiKey = "zpl_test",
            HttpMessageHandler = handler,
        });

        Assert.False(handler.AllowAutoRedirect);
    }

    // --- request shape ---

    [Fact]
    public async Task PostsJsonWithApiKeyAndUserAgent()
    {
        var handler = new FakeHandler(FakeHandler.PdfResponse());
        using var client = MakeClient(handler);
        await client.ConvertAsync(new ConvertRequest(Zpl) { Dpmm = Dpmm.D12, Format = LabelFormat.Pdf });

        var (message, body) = Assert.Single(handler.Requests);
        Assert.Equal("https://api.zpljet.com/v1/convert", message.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, message.Method);
        Assert.Equal("zpl_test", Assert.Single(message.Headers.GetValues("X-API-Key")));
        Assert.Equal(
            $"zpljet-dotnet/{ZplJetClient.Version}",
            Assert.Single(message.Headers.GetValues("User-Agent")));

        using var parsed = JsonDocument.Parse(body);
        Assert.Equal(Zpl, parsed.RootElement.GetProperty("zpl").GetString());
        Assert.Equal(12, parsed.RootElement.GetProperty("dpmm").GetInt32());
        Assert.Equal("pdf", parsed.RootElement.GetProperty("format").GetString());
    }

    [Fact]
    public async Task OmitsUnsetParameters()
    {
        var handler = new FakeHandler(FakeHandler.PdfResponse());
        using var client = MakeClient(handler);
        await client.ConvertAsync(new ConvertRequest(Zpl));

        using var parsed = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Single(parsed.RootElement.EnumerateObject()); // only "zpl"
    }

    [Fact]
    public void RejectsEmptyZpl()
    {
        Assert.Throws<ArgumentException>(() => new ConvertRequest(""));
    }

    // --- data mode ---

    [Fact]
    public async Task ReturnsBytesContentTypeAndId()
    {
        var handler = new FakeHandler(FakeHandler.PdfResponse("conv_abc", "%PDF-1.7"u8.ToArray()));
        using var client = MakeClient(handler);
        LabelData label = await client.ConvertAsync(new ConvertRequest(Zpl));

        Assert.Equal("%PDF-1.7"u8.ToArray(), label.Data);
        Assert.Equal("application/pdf", label.ContentType);
        Assert.Equal("conv_abc", label.Id);
    }

    // --- url mode ---

    [Fact]
    public async Task ReturnsParsedHostedLabel()
    {
        var handler = new FakeHandler(FakeHandler.HostedResponse(pages: 2, retentionDays: 7));
        using var client = MakeClient(handler);
        HostedLabel hosted = await client.ConvertToUrlAsync(new ConvertRequest(Zpl));

        Assert.StartsWith("https://", hosted.Url);
        Assert.Equal(2, hosted.Pages);
        Assert.Equal(7, hosted.RetentionDays);
        Assert.Equal("conv_456", hosted.Id);
        Assert.Equal(DateTimeOffset.Parse("2026-07-10T00:00:00Z"), hosted.ExpiresAt);

        using var parsed = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("url", parsed.RootElement.GetProperty("output").GetString());
    }

    [Fact]
    public async Task RejectsMalformedHostedSuccessWithoutRetry()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("""{"id":"conv_456"}"""u8.ToArray()),
        };
        var handler = new FakeHandler(response);
        using var client = MakeClient(handler, maxRetries: 5);

        var exception = await Assert.ThrowsAsync<ZplJetException>(
            () => client.ConvertToUrlAsync(new ConvertRequest(Zpl)));
        Assert.Contains("Invalid", exception.Message);
        Assert.Single(handler.Requests);
    }

    // --- error mapping ---

    [Fact]
    public async Task Maps400ToBadRequestWithParam()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(
            400, "invalid_request", "zpl: no label found", """ "param":"zpl" """.Trim()));
        using var client = MakeClient(handler);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => client.ConvertAsync(new ConvertRequest("nope")));
        Assert.Equal(400, exception.Status);
        Assert.Equal("invalid_request", exception.Code);
        Assert.Equal("zpl", exception.Param);
        Assert.Equal("https://zpljet.com/docs/errors#invalid_request", exception.DocUrl);
    }

    [Fact]
    public async Task Maps401ToAuthenticationException()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(401, "invalid_api_key"));
        using var client = MakeClient(handler);
        await Assert.ThrowsAsync<AuthenticationException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
    }

    [Fact]
    public async Task Maps413ToPayloadTooLargeException()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(413, "payload_too_large"));
        using var client = MakeClient(handler);

        var exception = await Assert.ThrowsAsync<PayloadTooLargeException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Equal(413, exception.Status);
        Assert.Equal("payload_too_large", exception.Code);
    }

    [Fact]
    public async Task Maps402ToQuotaExceededWithContext()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(
            402, "quota_exceeded", "Monthly quota exceeded",
            """ "plan":"free","quota":500,"used":500,"resetsAt":"2026-08-01T00:00:00.000Z" """.Trim()));
        using var client = MakeClient(handler);

        var exception = await Assert.ThrowsAsync<QuotaExceededException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Equal("free", exception.Plan);
        Assert.Equal(500, exception.Quota);
        Assert.Equal(500, exception.Used);
        Assert.Equal("2026-08-01T00:00:00.000Z", exception.ResetsAt);
    }

    [Fact]
    public async Task Maps403ToPermissionDeniedWithDistinguishingCode()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(403, "hosting_not_allowed"));
        using var client = MakeClient(handler);

        var exception = await Assert.ThrowsAsync<PermissionDeniedException>(
            () => client.ConvertToUrlAsync(new ConvertRequest(Zpl)));
        Assert.Equal("hosting_not_allowed", exception.Code);
    }

    [Fact]
    public async Task ConversionFailedIsNeverRetried()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(
            502, "conversion_failed", "Could not render", """ "conversionId":"conv_x" """.Trim()));
        using var client = MakeClient(handler, maxRetries: 5);

        var exception = await Assert.ThrowsAsync<ConversionFailedException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Equal("conv_x", exception.ConversionId);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task UnknownCodeYieldsPlainApiExceptionWithRaw()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(418, "future_code", "??"));
        using var client = MakeClient(handler);

        var exception = await Assert.ThrowsAsync<ApiException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Equal(typeof(ApiException), exception.GetType());
        Assert.Equal(418, exception.Status);
        Assert.Equal("future_code", exception.Code);
    }

    [Fact]
    public async Task NonJsonErrorBodyGetsDefaultMessage()
    {
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)
        {
            Content = new ByteArrayContent("<html>Bad Gateway</html>"u8.ToArray()),
        };
        var handler = new FakeHandler(response);
        using var client = MakeClient(handler);

        var exception = await Assert.ThrowsAsync<ApiException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Equal(503, exception.Status);
        Assert.Contains("HTTP 503", exception.Message);
    }

    // --- retries ---

    [Fact]
    public async Task RetriesA429AndSucceeds()
    {
        var handler = new FakeHandler(
            FakeHandler.ErrorResponse(429, "rate_limit_exceeded", "slow down", """ "retryAfter":0 """.Trim()),
            FakeHandler.PdfResponse());
        using var client = MakeClient(handler, maxRetries: 2);

        LabelData label = await client.ConvertAsync(new ConvertRequest(Zpl));
        Assert.Equal("application/pdf", label.ContentType);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task ServiceUnavailableRetryHonorsBodyRetryAfter()
    {
        var handler = new FakeHandler(
            FakeHandler.ErrorResponse(
                503,
                "service_unavailable",
                "try later",
                """ "retryAfter":0.01 """.Trim()),
            FakeHandler.PdfResponse());
        using var client = MakeClient(handler, maxRetries: 1);

        var elapsed = Stopwatch.StartNew();
        await client.ConvertAsync(new ConvertRequest(Zpl));
        elapsed.Stop();

        Assert.Equal(2, handler.Requests.Count);
        Assert.True(elapsed.Elapsed < TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public async Task NegativeRetryAfterRetriesImmediately()
    {
        var handler = new FakeHandler(
            FakeHandler.ErrorResponse(
                503,
                "service_unavailable",
                "try later",
                """ "retryAfter":-1 """.Trim()),
            FakeHandler.PdfResponse());
        using var client = MakeClient(handler, maxRetries: 1);

        await client.ConvertAsync(new ConvertRequest(Zpl));

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task HugeRetryAfterIsCapped()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(
            503,
            "service_unavailable",
            "try later",
            """ "retryAfter":1e100 """.Trim()));
        using var client = MakeClient(handler);

        var exception = await Assert.ThrowsAsync<ServiceUnavailableException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));

        Assert.Equal(TimeSpan.FromSeconds(30), exception.RetryAfter);
    }

    [Fact]
    public async Task ThrowsRateLimitWithContextOnceExhausted()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(
            429, "rate_limit_exceeded", "slow down",
            """ "retryAfter":0,"retryAt":"2026-07-07T00:00:01.000Z" """.Trim()));
        using var client = MakeClient(handler, maxRetries: 2);

        var exception = await Assert.ThrowsAsync<RateLimitException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Equal(TimeSpan.Zero, exception.RetryAfter);
        Assert.Equal("2026-07-07T00:00:01.000Z", exception.RetryAt);
        Assert.Equal(3, handler.Requests.Count); // 1 attempt + 2 retries
    }

    [Fact]
    public async Task RetriesConnectionErrorsAndSucceeds()
    {
        var handler = new FakeHandler(
            new HttpRequestException("connection reset"),
            FakeHandler.PdfResponse());
        using var client = MakeClient(handler, maxRetries: 1);

        LabelData label = await client.ConvertAsync(new ConvertRequest(Zpl));
        Assert.Equal("application/pdf", label.ContentType);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task WrapsPersistentNetworkFailureInApiConnectionException()
    {
        var cause = new HttpRequestException("connection reset");
        var handler = new FakeHandler(cause);
        using var client = MakeClient(handler, maxRetries: 1);

        var exception = await Assert.ThrowsAsync<ApiConnectionException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Same(cause, exception.InnerException);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task RetriesTransient5xxWithoutStructuredBody()
    {
        var broken = new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError)
        {
            Content = new ByteArrayContent("oops"u8.ToArray()),
        };
        var handler = new FakeHandler(broken, FakeHandler.PdfResponse());
        using var client = MakeClient(handler, maxRetries: 1);

        LabelData label = await client.ConvertAsync(new ConvertRequest(Zpl));
        Assert.Equal("application/pdf", label.ContentType);
    }

    [Fact]
    public async Task MaxRetriesZeroFailsOnFirstError()
    {
        var handler = new FakeHandler(
            FakeHandler.ErrorResponse(429, "rate_limit_exceeded", "slow down", """ "retryAfter":0 """.Trim()));
        using var client = MakeClient(handler);

        await Assert.ThrowsAsync<RateLimitException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task NeverRetries4xxClientErrors()
    {
        var handler = new FakeHandler(FakeHandler.ErrorResponse(
            400, "invalid_request", "bad", """ "param":"zpl" """.Trim()));
        using var client = MakeClient(handler, maxRetries: 5);

        await Assert.ThrowsAsync<BadRequestException>(
            () => client.ConvertAsync(new ConvertRequest("x")));
        Assert.Single(handler.Requests);
    }

    // --- timeouts & cancellation ---

    [Fact]
    public async Task TimesOutAnAttemptAndThrowsApiTimeout()
    {
        var handler = new FakeHandler(
            (Func<CancellationToken, Task<HttpResponseMessage>>)(async ct =>
            {
                await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
                throw new InvalidOperationException("unreachable");
            }));
        using var client = new ZplJetClient(new ZplJetClientOptions
        {
            ApiKey = "zpl_test",
            MaxRetries = 0,
            Timeout = TimeSpan.FromMilliseconds(50),
            HttpMessageHandler = handler,
        });

        await Assert.ThrowsAsync<ApiTimeoutException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
    }

    [Fact]
    public async Task CallerCancellationPropagatesAndIsNeverRetried()
    {
        var handler = new FakeHandler(
            (Func<CancellationToken, Task<HttpResponseMessage>>)(async ct =>
            {
                await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
                throw new InvalidOperationException("unreachable");
            }));
        using var client = MakeClient(handler, maxRetries: 5);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl), cts.Token));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task AlreadyCancelledTokenShortCircuits()
    {
        var handler = new FakeHandler(FakeHandler.PdfResponse());
        using var client = MakeClient(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl), cts.Token));
        Assert.Empty(handler.Requests);
    }
}
