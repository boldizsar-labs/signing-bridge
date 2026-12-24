using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SsDirectSignerBridge;

/// <summary>The token-holder endpoints of the sign-service (/api/v1/approval), directly or through the web app.</summary>
internal sealed class ApprovalClient(HttpClient http, Uri service, string token)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<SessionView> GetAsync(CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, Url("")), ct);

    public Task<SessionView> SendCertificateAsync(IEnumerable<byte[]> chain, CancellationToken ct) =>
        PostAsync("/certificate", new { chain = chain.Select(Convert.ToBase64String).ToList() }, ct);

    public Task<SessionView> SendSignaturesAsync(IEnumerable<byte[]> values, CancellationToken ct) =>
        PostAsync("/signatures", new { values = values.Select(Convert.ToBase64String).ToList() }, ct);

    public Task<SessionView> RejectAsync(string reason, CancellationToken ct) =>
        PostAsync("/reject", new { reason }, ct);

    private Task<SessionView> PostAsync(string path, object body, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, Url(path)) { Content = JsonContent.Create(body, options: Json) }, ct);

    private Uri Url(string path) => new(service.ToString().TrimEnd('/') + "/api/v1/approval" + path);

    private async Task<SessionView> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Add("Sign-Token", token);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException e)
        {
            throw new BridgeException(Loc.T("A szolgáltatás nem érhető el ({0}): {1}", service.Host, e.Message), e);
        }
        using (response)
        {
            string body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new BridgeException(Loc.T("Az aláírási munkamenet lezárult vagy lejárt. A részleteket a webes felület mutatja."));
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new BridgeException(Loc.T("Túl sok sikertelen próbálkozás, várjon egy percet."));
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new BridgeException(Loc.T("A szolgáltatás hibát adott ({0}): {1}", (int)response.StatusCode, ErrorText(body)));
            }
            return JsonSerializer.Deserialize<SessionView>(body, Json)
                ?? throw new BridgeException(Loc.T("A szolgáltatás üres választ adott."));
        }
    }

    private static string ErrorText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.GetString() is { } s)
            {
                return s;
            }
        }
        catch (JsonException)
        {
            // not JSON: the body as it is
        }
        return body.Length > 300 ? body[..300] : body;
    }
}

internal sealed record SessionView(
    string State,
    string? Description,
    List<string> Documents,
    DateTimeOffset ExpiresAt,
    string? Signer,
    List<ToSignView>? ToSign,
    string? ExpectedSigner)
{
    public const string WaitingCertificate = "WAITING_CERTIFICATE";
    public const string WaitingSignature = "WAITING_SIGNATURE";
    public const string Signed = "SIGNED";
    public const string Failed = "FAILED";
}

internal sealed record ToSignView(
    string Name,
    string DigestAlgorithm,
    string Digest,
    string Mechanism,
    string Data,
    string? MessageMechanism,
    string? Message);
