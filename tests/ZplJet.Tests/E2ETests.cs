using Xunit;

namespace ZplJet.Tests;

internal sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ZPLJET_API_KEY")))
        {
            Skip = "ZPLJET_API_KEY not set";
        }
    }
}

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

    [E2EFact]
    [Trait("Category", "E2E")]
    public async Task ConvertsZplToPdf()
    {
        using var client = MakeClient();
        LabelData label = await client.ConvertAsync(new ConvertRequest(Zpl));

        Assert.Equal("application/pdf", label.ContentType);
        Assert.NotEmpty(label.Id);
        Assert.Equal("%PDF"u8.ToArray(), label.Data[..4]);
    }

    [E2EFact]
    [Trait("Category", "E2E")]
    public async Task ConvertsZplToPng()
    {
        using var client = MakeClient();
        LabelData label = await client.ConvertAsync(
            new ConvertRequest(Zpl) { Format = LabelFormat.Png, Dpmm = Dpmm.D12 });

        Assert.Equal("image/png", label.ContentType);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, label.Data[..4]);
    }

    [E2EFact]
    [Trait("Category", "E2E")]
    public async Task RejectsInvalidZpl()
    {
        using var client = MakeClient();
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => client.ConvertAsync(new ConvertRequest("not zpl at all")));
        Assert.Equal("zpl", exception.Param);
    }

    [E2EFact]
    [Trait("Category", "E2E")]
    public async Task RejectsBadApiKey()
    {
        using var client = MakeClient("zpl_definitely_not_a_real_key");
        await Assert.ThrowsAsync<AuthenticationException>(
            () => client.ConvertAsync(new ConvertRequest(Zpl)));
    }

    [E2EFact]
    [Trait("Category", "E2E")]
    public async Task HostsFileOrCleanlyRefusesOnFreePlan()
    {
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
            return;
        }
    }
}
