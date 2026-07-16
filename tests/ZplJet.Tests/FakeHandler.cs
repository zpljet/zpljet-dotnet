using System.Net;
using System.Text;

namespace ZplJet.Tests;

/// <summary>
/// Scriptable <see cref="HttpMessageHandler"/> — serves the given responses
/// in order (repeating the last one). Exception entries are thrown instead
/// of returned. Records every request (with its body read eagerly).
/// </summary>
public sealed class FakeHandler : HttpMessageHandler
{
    private readonly List<object> _results;
    private int _index;

    public List<(HttpRequestMessage Message, string Body)> Requests { get; } = [];

    public FakeHandler(params object[] results)
    {
        _results = [.. results];
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null
            ? ""
            : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));

        object result = _results[Math.Min(_index, _results.Count - 1)];
        _index++;
        return result switch
        {
            Exception exception => throw exception,
            Func<CancellationToken, Task<HttpResponseMessage>> factory =>
                await factory(cancellationToken),
            HttpResponseMessage response => Clone(response),
            _ => throw new InvalidOperationException("Unsupported FakeHandler entry"),
        };
    }

    /// <summary>Responses may be served more than once — clone so each is fresh.</summary>
    private static HttpResponseMessage Clone(HttpResponseMessage template)
    {
        var clone = new HttpResponseMessage(template.StatusCode);
        if (template.Content is ByteArrayContent)
        {
            byte[] bytes = template.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            var content = new ByteArrayContent(bytes);
            foreach (var header in template.Content.Headers)
            {
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            clone.Content = content;
        }
        foreach (var header in template.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        return clone;
    }

    public static HttpResponseMessage ErrorResponse(
        int status, string code, string message = "message", string extraJson = "")
    {
        string extra = extraJson.Length > 0 ? extraJson + "," : "";
        string json =
            "{\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message + "\"," + extra +
            "\"docUrl\":\"https://zpljet.com/docs/errors#" + code + "\"}}";
        var response = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(json)),
        };
        response.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        return response;
    }

    public static HttpResponseMessage PdfResponse(
        string conversionId = "conv_123", byte[]? bytes = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes ?? "%PDF-fake"u8.ToArray()),
        };
        response.Content.Headers.TryAddWithoutValidation("Content-Type", "application/pdf");
        response.Headers.TryAddWithoutValidation("X-Conversion-Id", conversionId);
        return response;
    }

    public static HttpResponseMessage HostedResponse(int pages = 1, int retentionDays = 3)
    {
        string json = $$"""
            {"id":"conv_456","url":"https://files.example/conv_456.pdf","pages":{{pages}},
             "retentionDays":{{retentionDays}},"expiresAt":"2026-07-10T00:00:00.000Z"}
            """;
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(json)),
        };
        response.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        return response;
    }
}
