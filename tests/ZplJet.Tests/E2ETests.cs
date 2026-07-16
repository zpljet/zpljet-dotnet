using Xunit;

namespace ZplJet.Tests;

/// <summary>
/// End-to-end tests against a real ZPLJet API.
///
/// Skipped unless ZPLJET_API_KEY is set — they consume real quota:
/// <code>
/// ZPLJET_API_KEY=zpl_… dotnet test --filter Category=E2E
/// </code>
/// Point them at a local/staging stack with ZPLJET_BASE_URL (e.g.
/// http://localhost:3000).
/// </summary>
public class E2ETests
{
    private const string Zpl = "^XA^FO50,50^A0N,50,50^FDZPLJet e2e^FS^XZ";

    private static string? ApiKey => Environment.GetEnvironmentVariable("ZPLJET_API_KEY");
    private static string? BaseUrl => Environment.GetEnvironmentVariable("ZPLJET_BASE_URL");

    private static ZplJetClient MakeClient(string? apiKey = null) =>
        new(new ZplJetClientOptions
        {
            ApiKey = apiKey ?? ApiKey ?? "",
            BaseUrl = BaseUrl ?? "https://api.zpljet.com",
        });

    // xunit has no built-in env-var skip; SkippableFact would add a dependency,
    // so each test just returns early when no key is configured.
    private static bool Skipped => string.IsNullOrEmpty(ApiKey);

    [Fact]
    [Trait("Category", "E2E")]
    public async Task ConvertsZplToPdf()
    {
        if (Skipped) return;
        using var client = MakeClient();
        LabelData label = await client.ConvertAsync(new ConvertRequest(Zpl));

        Assert.Equal("application/pdf", label.ContentType);
        Assert.NotEmpty(label.Id);
        Assert.Equal("%PDF"u8.ToArray(), label.Data[..4]);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task ConvertsZplToPng()
    {
        if (Skipped) return;
        using var client = MakeClient();
        LabelData label = await client.ConvertAsync(
            new ConvertRequest(Zpl) { Format = LabelFormat.Png, Dpmm = Dpmm.D12 });

        Assert.Equal("image/png", label.ContentType);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, label.Data[..4]);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task RejectsInvalidZpl()
    {
        if (Skipped) return;
        using var client = MakeClient();
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => client.ConvertAsync(new ConvertRequest("not zpl at all")));
        Assert.Equal("zpl", exception.Param);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task RejectsBadApiKey()
    {
        if (Skipped) return;
        using var client = MakeClient("zpl_definitely_not_a_real_key");
        await Assert.ThrowsAsync<AuthenticationException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task HostsFileOrCleanlyRefusesOnFreePlan()
    {
        if (Skipped) return;
        using var client = MakeClient();
        try
        {
            HostedLabel hosted = await client.ConvertToUrlAsync(new ConvertRequest(Zpl));
            Assert.StartsWith("http", hosted.Url);
            Assert.True(hosted.Pages >= 1);
            Assert.True(hosted.ExpiresAt > DateTimeOffset.UtcNow);
        }
        catch (PermissionDeniedException)
        {
            // Free-plan keys can't host — the typed refusal is the correct behavior.
        }
    }
}
