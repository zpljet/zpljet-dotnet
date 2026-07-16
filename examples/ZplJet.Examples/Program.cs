// Runnable examples for the ZplJet SDK.
//
//   ZPLJET_API_KEY=zpl_… dotnet run --project examples/ZplJet.Examples -- pdf
//
// Commands: pdf | png | hosted | errors | batch

using ZplJet;

string apiKey = Environment.GetEnvironmentVariable("ZPLJET_API_KEY")
    ?? throw new InvalidOperationException("Set ZPLJET_API_KEY first.");

using var zpljet = new ZplJetClient(apiKey);

switch (args.FirstOrDefault() ?? "pdf")
{
    case "pdf":
        await ConvertToPdf();
        break;
    case "png":
        await ConvertToPng();
        break;
    case "hosted":
        await HostedUrl();
        break;
    case "errors":
        await ErrorHandling();
        break;
    case "batch":
        await BatchWithConcurrency();
        break;
    default:
        Console.Error.WriteLine("Unknown example. Use: pdf | png | hosted | errors | batch");
        Environment.Exit(1);
        break;
}

// --- Convert ZPL to a PDF and save it locally. ---
async Task ConvertToPdf()
{
    LabelData label = await zpljet.ConvertAsync(
        new ConvertRequest("^XA^FO50,50^A0N,50,50^FDHello from ZPLJet^FS^XZ"));

    await File.WriteAllBytesAsync("label.pdf", label.Data);
    Console.WriteLine($"Saved label.pdf ({label.Data.Length} bytes, conversion {label.Id})");
}

// --- Render a 300 dpi PNG preview of a 4x6" shipping label. ---
async Task ConvertToPng()
{
    LabelData label = await zpljet.ConvertAsync(new ConvertRequest(
        "^XA" +
        "^FO40,40^A0N,60,60^FDACME Logistics^FS" +
        "^FO40,130^BY3^BCN,120,Y,N,N^FD123456789012^FS" +
        "^XZ")
    {
        Format = LabelFormat.Png,
        Dpmm = Dpmm.D12, // 300 dpi
        WidthMm = 101.6,
        HeightMm = 152.4,
    });

    await File.WriteAllBytesAsync("label.png", label.Data);
    Console.WriteLine($"Saved label.png ({label.Data.Length} bytes)");
}

// --- Host the rendered PDF and get a public URL back (paid plans). ---
async Task HostedUrl()
{
    try
    {
        HostedLabel hosted = await zpljet.ConvertToUrlAsync(
            new ConvertRequest("^XA^FO50,50^A0N,50,50^FDHosted label^FS^XZ"));

        Console.WriteLine($"URL:      {hosted.Url}");
        Console.WriteLine($"Pages:    {hosted.Pages}");
        Console.WriteLine($"Retained: {hosted.RetentionDays} days (deleted {hosted.ExpiresAt:O})");
    }
    catch (PermissionDeniedException exception)
    {
        Console.WriteLine($"Hosting not available on this plan: {exception.Message}");
    }
}

// --- Handle every error the API can throw, with typed context fields. ---
async Task ErrorHandling()
{
    try
    {
        // Deliberately invalid — there is no ^XA…^XZ block.
        await zpljet.ConvertAsync(new ConvertRequest("this is not zpl"));
    }
    catch (BadRequestException exception)
    {
        Console.WriteLine($"Invalid request — field \"{exception.Param}\": {exception.Message}");
        Console.WriteLine($"Docs: {exception.DocUrl}");
    }
    catch (AuthenticationException)
    {
        Console.WriteLine("Bad API key — create one at https://zpljet.com/dashboard");
    }
    catch (QuotaExceededException exception)
    {
        Console.WriteLine($"Quota: {exception.Used}/{exception.Quota} used, resets {exception.ResetsAt}");
    }
    catch (RateLimitException exception)
    {
        // The SDK already retried with backoff before throwing this.
        Console.WriteLine($"Still rate-limited — retry after {exception.RetryAfter} ({exception.RetryAt})");
    }
    catch (ConversionFailedException exception)
    {
        Console.WriteLine($"Engine rejected the ZPL — support id: {exception.ConversionId}");
    }
    catch (ApiConnectionException exception)
    {
        Console.WriteLine($"Network/timeout problem after retries: {exception.Message}");
    }
}

// --- Convert a batch of labels with a small concurrency limit so you stay
// --- under your plan's per-second rate limit (the SDK still auto-retries 429s).
async Task BatchWithConcurrency()
{
    string[] orders = ["A-1001", "A-1002", "A-1003", "A-1004", "A-1005", "A-1006"];
    using var limiter = new SemaphoreSlim(2); // match your plan's rate limit

    await Task.WhenAll(orders.Select(async orderId =>
    {
        await limiter.WaitAsync();
        try
        {
            LabelData label = await zpljet.ConvertAsync(new ConvertRequest(
                $"^XA^FO40,40^A0N,50,50^FDOrder {orderId}^FS" +
                $"^FO40,120^BY3^BCN,100,Y,N,N^FD{orderId}^FS^XZ"));
            await File.WriteAllBytesAsync($"{orderId}.pdf", label.Data);
            Console.WriteLine($"✓ {orderId}.pdf");
        }
        finally
        {
            limiter.Release();
        }
    }));

    Console.WriteLine($"Done — {orders.Length} labels rendered.");
}
