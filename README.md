# ZplJet

Official .NET SDK for the [ZPLJet](https://zpljet.com) API — fast ZPL → PDF/PNG conversion.

[![NuGet](https://img.shields.io/nuget/v/ZplJet.svg)](https://www.nuget.org/packages/ZplJet)
[![CI](https://github.com/zpljet/zpljet-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/zpljet/zpljet-dotnet/actions/workflows/ci.yml)
[![license](https://img.shields.io/badge/license-MIT-blue.svg)](./LICENSE)

- **Zero dependencies** on modern .NET (a single `System.Text.Json` reference on `netstandard2.0` only)
- **Fully documented** — XML docs on every public member, typed results and exceptions
- **Reliable by default** — automatic retries with exponential backoff (honoring `Retry-After`), per-attempt timeouts, `CancellationToken` support
- **Broad reach** — targets `net8.0` and `netstandard2.0` (works on .NET Framework 4.7.2+, .NET 6/8/10, Unity, Mono)

## Installation

```sh
dotnet add package ZplJet
```

## Quickstart

Create an API key in the [dashboard](https://zpljet.com/dashboard) (keys look like `zpl_…`), then:

```csharp
using ZplJet;

using var zpljet = new ZplJetClient(Environment.GetEnvironmentVariable("ZPLJET_API_KEY")!);

LabelData label = await zpljet.ConvertAsync(
    new ConvertRequest("^XA^FO50,50^A0N,50,50^FDHello^FS^XZ"));

// label.Data is the raw PDF bytes — nothing is stored server-side.
await File.WriteAllBytesAsync("label.pdf", label.Data);
```

> **Keep your API key server-side.** Anyone with the key can spend your quota.
> Create one `ZplJetClient` and reuse it — it is thread-safe and pools its
> HTTP connections.

## Usage

### Convert to PDF or PNG

`ConvertRequest` covers the data-mode conversion parameters; unset values use
the API defaults. Hosted URL output is exposed separately as
`ConvertToUrlAsync`, not as an `Output` field:

```csharp
LabelData label = await zpljet.ConvertAsync(new ConvertRequest(zpl)
{
    Format = LabelFormat.Png,  // Pdf (default) | Png
    Dpmm = Dpmm.D12,           // D6 | D8 (default, 203 dpi) | D12 (300 dpi) | D24 (600 dpi)
    WidthMm = 101.6,           // label width, default 4 in
    HeightMm = 152.4,          // label height, default 6 in
});

label.Data;        // byte[] — the file
label.ContentType; // "application/pdf" | "image/png"
label.Id;          // conversion id (shows up in your dashboard)
```

### Hosted URLs (paid plans)

`ConvertToUrlAsync` has ZPLJet host the file and returns a public link
instead of the bytes. Files are retained for your account's retention window
(a dashboard setting, up to your plan's maximum).

```csharp
HostedLabel hosted = await zpljet.ConvertToUrlAsync(new ConvertRequest(zpl));

hosted.Url;           // public URL to the PDF (works until the file is deleted)
hosted.Pages;         // pages rendered (one per ^XA…^XZ block)
hosted.RetentionDays; // how long the file is kept
hosted.ExpiresAt;     // when the file is deleted and the URL stops working (DateTimeOffset, UTC)
```

### Error handling

Every API error code maps to a dedicated exception, so you branch with
`catch` clauses — no string matching:

```csharp
try
{
    LabelData label = await zpljet.ConvertAsync(new ConvertRequest(zpl));
}
catch (BadRequestException ex)
{
    Console.WriteLine($"Invalid request ({ex.Param}): {ex.Message}");
}
catch (QuotaExceededException ex)
{
    Console.WriteLine($"Quota used up ({ex.Used}/{ex.Quota}), resets {ex.ResetsAt}");
}
catch (RateLimitException ex)
{
    Console.WriteLine($"Rate limited — retry after {ex.RetryAfter}"); // already auto-retried
}
catch (ConversionFailedException ex)
{
    Console.WriteLine($"Engine rejected the ZPL (conversion {ex.ConversionId})");
}
catch (ApiConnectionException ex)
{
    Console.WriteLine($"Network problem: {ex.Message}"); // already auto-retried
}
```

| Exception | Status | `error.code` | Extra properties |
| --- | --- | --- | --- |
| `BadRequestException` | 400 | `invalid_request` | `Param` |
| `AuthenticationException` | 401 | `missing_api_key` · `invalid_api_key` | — |
| `QuotaExceededException` | 402 | `quota_exceeded` | `Plan`, `Quota`, `Used`, `ResetsAt` |
| `PermissionDeniedException` | 403 | `hosting_not_allowed` · `no_retention_enforced` | — |
| `PayloadTooLargeException` | 413 | `payload_too_large` | — |
| `RateLimitException` | 429 | `rate_limit_exceeded` | `RetryAfter`, `RetryAt` |
| `ConversionFailedException` | 502 | `conversion_failed` | `ConversionId` |
| `ServiceUnavailableException` | 503 | `service_unavailable` | `RetryAfter` |
| `ApiException` | any | anything else | `Status`, `Code`, `Raw` |
| `ApiTimeoutException` | — | (an attempt timed out) | — |
| `ApiConnectionException` | — | (request never got a response) | — |

All of these extend `ZplJetException`, and every HTTP error carries `Status`,
`Code`, `DocUrl`, and the raw error payload in `Raw`. Full code reference:
[zpljet.com/docs/errors](https://zpljet.com/docs/errors).

### Retries

Rate limits (429), transient server errors (5xx), timeouts, and network
failures are retried automatically — up to 2 times by default, with
exponential backoff, honoring the server's `Retry-After`. A 503
`service_unavailable` means the render engine is temporarily unavailable; the
request was not charged against quota. A 502
`conversion_failed` is **not** retried: it means the engine rejected the ZPL
itself, so a retry would fail identically.

### Timeouts & cancellation

Each attempt has a 60-second timeout by default, and every method takes a
`CancellationToken`:

```csharp
using var zpljet = new ZplJetClient(new ZplJetClientOptions
{
    ApiKey = "zpl_…",                          // required
    BaseUrl = "https://api.zpljet.com",        // default
    Timeout = TimeSpan.FromSeconds(10),        // per-attempt timeout
    MaxRetries = 5,                            // automatic retries
    HttpMessageHandler = myHandler,            // optional proxy/test handler
});

using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
await zpljet.ConvertAsync(new ConvertRequest(zpl), cts.Token);
```

A timed-out attempt throws `ApiTimeoutException` (after retries); your own
cancellation surfaces as `OperationCanceledException` and is never retried.

## Examples

Runnable examples live in [`examples/`](./examples):

```sh
ZPLJET_API_KEY=zpl_… dotnet run --project examples/ZplJet.Examples -- pdf
# commands: pdf | png | hosted | errors | batch
```

## Contributing & development

```sh
dotnet build          # builds net8.0 + netstandard2.0
dotnet test           # unit tests (no network)

# End-to-end tests against the live API (uses your quota):
ZPLJET_API_KEY=zpl_… dotnet test --filter Category=E2E
```

## License

[MIT](./LICENSE)
