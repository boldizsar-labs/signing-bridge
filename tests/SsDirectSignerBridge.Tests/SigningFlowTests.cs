using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SsDirectSignerBridge.Tests;

public class SigningFlowTests
{
    /// <summary>The sign-service's approval endpoints as a state machine, enough for the flow.</summary>
    private sealed class FakeService(string? expectedSigner, int documents) : HttpMessageHandler
    {
        public string State = "WAITING_CERTIFICATE";
        public byte[]? Certificate;
        public List<byte[]> Signatures = [];
        public string? Rejected;
        public int PreparePolls = 2;
        public string Mechanism = "NONEwithRSA";
        public string? Signer;
        public readonly byte[][] Digests = Enumerable.Range(0, documents)
            .Select(i => SHA256.HashData(Encoding.UTF8.GetBytes("doc" + i))).ToArray();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("tok", request.Headers.GetValues("Sign-Token").Single());
            string path = request.RequestUri!.AbsolutePath;
            JsonNode? body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct));
            switch (path)
            {
                case "/api/v1/approval/certificate":
                    Certificate = Convert.FromBase64String(body!["chain"]![0]!.GetValue<string>());
                    State = "CERTIFICATE";
                    break;
                case "/api/v1/approval/signatures":
                    Signatures = body!["values"]!.AsArray().Select(v => Convert.FromBase64String(v!.GetValue<string>())).ToList();
                    State = "SIGNED";
                    break;
                case "/api/v1/approval/reject":
                    Rejected = body!["reason"]!.GetValue<string>();
                    State = "FAILED";
                    break;
                default:
                    if (State == "CERTIFICATE" && --PreparePolls <= 0)
                    {
                        State = "WAITING_SIGNATURE";
                    }
                    break;
            }
            var view = new
            {
                state = State,
                description = "teszt",
                documents = Enumerable.Range(0, Digests.Length).Select(i => $"d{i}.pdf"),
                expiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
                expectedSigner,
                signer = Signer,
                toSign = State == "WAITING_SIGNATURE"
                    ? Digests.Select((d, i) => new { name = $"d{i}.pdf", digestAlgorithm = "SHA256", digest = Convert.ToBase64String(d),
                        mechanism = Mechanism, data = "" })
                    : null,
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(view)) };
        }
    }

    private sealed class FakeUi(Func<IReadOnlyList<X509Certificate2>, X509Certificate2?> choose) : IBridgeUi
    {
        public int Choices;
        public SessionView? Request;
        public X509Certificate2? Certificate;
        public FlowResult? Completed;
        public string? Error;

        public void ShowRequest(SessionView request) => Request = request;
        public void SetCertificate(X509Certificate2 certificate) => Certificate = certificate;
        public void Progress(string message) { }
        public void SetCompleted(FlowResult result) => Completed = result;
        public void SetError(string message) => Error = message;
        public IntPtr ParentWindowHandle => IntPtr.Zero;

        public X509Certificate2? Choose(IReadOnlyList<X509Certificate2> candidates, string documents)
        {
            Choices++;
            return choose(candidates);
        }
    }

    private static (SigningFlow, FakeService, FakeUi) Flow(string? expected, X509Certificate2Collection certs,
        Func<IReadOnlyList<X509Certificate2>, X509Certificate2?>? choose = null, int documents = 2)
    {
        var service = new FakeService(expected, documents);
        var ui = new FakeUi(choose ?? (c => c[0]));
        var client = new ApprovalClient(new HttpClient(service), new Uri("https://sign-host:8098"), "tok");
        return (new SigningFlow(client, () => certs, ui, TimeProvider.System, TimeSpan.FromMilliseconds(10)), service, ui);
    }

    [Fact]
    public async Task SignsWithTheExpectedCertificateWithoutAsking()
    {
        using var mine = TestCertificates.Rsa("CN=En, SERIALNUMBER=42");
        using var stamp = TestCertificates.Rsa("CN=Ceg");
        var (flow, service, ui) = Flow("serialNumber:42", [stamp, mine]);

        Assert.Equal(FlowResult.Signed, await flow.RunAsync(CancellationToken.None));
        Assert.Equal(0, ui.Choices);
        Assert.Equal(2, ui.Request?.Documents.Count);
        Assert.NotNull(ui.Certificate);
        Assert.Equal(FlowResult.Signed, ui.Completed);
        Assert.Equal(mine.RawData, service.Certificate);
        Assert.Equal(2, service.Signatures.Count);
        using var pub = mine.GetRSAPublicKey()!;
        for (int i = 0; i < 2; i++)
        {
            Assert.True(pub.VerifyHash(service.Digests[i], service.Signatures[i], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
    }

    [Fact]
    public async Task AsksOnlyAmongSeveralMatches()
    {
        using var old = TestCertificates.Rsa("CN=En regi, SERIALNUMBER=42");
        using var renewed = TestCertificates.Rsa("CN=En uj, SERIALNUMBER=42");
        using var stamp = TestCertificates.Rsa("CN=Ceg");
        IReadOnlyList<X509Certificate2>? offered = null;
        var (flow, service, ui) = Flow("serialNumber:42", [old, stamp, renewed], c => { offered = c; return c[1]; });

        Assert.Equal(FlowResult.Signed, await flow.RunAsync(CancellationToken.None));
        Assert.Equal(1, ui.Choices);
        Assert.Equal(2, offered!.Count);
        Assert.Equal(renewed.RawData, service.Certificate);
    }

    [Fact]
    public async Task CancelledChoiceRejectsTheSession()
    {
        using var a = TestCertificates.Rsa("CN=A");
        using var b = TestCertificates.Rsa("CN=B");
        var (flow, service, ui) = Flow(null, [a, b], _ => null);

        Assert.Equal(FlowResult.Rejected, await flow.RunAsync(CancellationToken.None));
        Assert.Equal(FlowResult.Rejected, ui.Completed);
        Assert.NotNull(service.Rejected);
        Assert.Null(service.Certificate);
    }

    [Fact]
    public async Task UnknownMechanismRejectsInsteadOfSigning()
    {
        using var mine = TestCertificates.Rsa("CN=En");
        var (flow, service, _) = Flow(null, [mine]);
        service.Mechanism = "RSASSA-PSS";

        var e = await Assert.ThrowsAsync<BridgeException>(() => flow.RunAsync(CancellationToken.None));
        Assert.Contains("RSASSA-PSS", e.Message);
        Assert.Empty(service.Signatures);
        Assert.StartsWith("Unsupported signature mechanism", service.Rejected);
    }

    [Fact]
    public async Task RerunAfterTheCertificateWasSentUsesThatOne()
    {
        using var a = TestCertificates.Rsa("CN=A, O=Ceg");
        using var b = TestCertificates.Rsa("CN=B, O=Ceg");
        var (flow, service, ui) = Flow(null, [a, b], _ => throw new InvalidOperationException("must not ask"));
        service.State = "WAITING_SIGNATURE";
        service.Signer = "CN=B,O=Ceg";

        Assert.Equal(FlowResult.Signed, await flow.RunAsync(CancellationToken.None));
        Assert.Equal(0, ui.Choices);
        using var pub = b.GetRSAPublicKey()!;
        Assert.True(pub.VerifyHash(service.Digests[0], service.Signatures[0], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public async Task MissingCertificateRejectsAndTellsTheUser()
    {
        using var stamp = TestCertificates.Rsa("CN=Ceg");
        var (flow, service, _) = Flow("serialNumber:42", [stamp]);

        var e = await Assert.ThrowsAsync<BridgeException>(() => flow.RunAsync(CancellationToken.None));
        Assert.Contains("serialNumber:42", e.Message);
        Assert.Equal("No matching certificate on the computer", service.Rejected);
    }
}
