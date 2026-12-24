using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge.Tests;

public class BridgeLinkTests
{
    [Fact]
    public void ParsesTheWebAppsLink()
    {
        var link = BridgeLink.Parse("sign-client://sign?service=https%3A%2F%2Fsign-host%3A8098&token=abc_DEF-1");
        Assert.Equal(new Uri("https://sign-host:8098"), link.Service);
        Assert.Equal("abc_DEF-1", link.Token);
    }

    [Fact]
    public void AcceptsAnHtmlEscapedLink()
    {
        var link = BridgeLink.Parse("sign-client://sign?service=https%3A%2F%2Fsign-host%3A8098&amp;token=t1");
        Assert.Equal("t1", link.Token);
    }

    [Theory]
    [InlineData("https://sign-host:8098/?token=x")]
    [InlineData("sign-client://sign?service=https%3A%2F%2Fsign-host")]
    [InlineData("sign-client://sign?service=file%3A%2F%2Fc%2Fx&token=t")]
    public void RefusesOtherLinks(string link) => Assert.Throws<BridgeException>(() => BridgeLink.Parse(link));
}

public class BridgeSettingsTests
{
    private readonly BridgeSettings _settings = new(["https://sign-host:8098", "https://sign.example.hu/direct-signer/"]);

    [Theory]
    [InlineData("https://sign-host:8098", true)]
    [InlineData("https://SIGN-HOST:8098/", true)]
    [InlineData("https://sign.example.hu/direct-signer", true)]
    [InlineData("https://sign.example.hu/direct-signer/x", true)]
    [InlineData("https://sign-host:8099", false)]
    [InlineData("http://sign-host:8098", false)]
    [InlineData("https://sign-host.evil.hu:8098", false)]
    [InlineData("https://sign.example.hu/direct-signer-other", false)]
    [InlineData("https://sign.example.hu/", false)]
    public void OnlyAllowedServices(string service, bool allowed) =>
        Assert.Equal(allowed, _settings.IsAllowed(new Uri(service)));
}

public class ExpectedSignerTests
{
    [Fact]
    public void MatchesBySerialNumberOrSha256()
    {
        using var mine = TestCertificates.Rsa("CN=Teszt Elek, SERIALNUMBER=1.3.6.1.4.1.21528.2.2.1.12345");
        using var other = TestCertificates.Rsa("CN=Teszt Elek, SERIALNUMBER=1.3.6.1.4.1.21528.2.2.1.1");
        var bySerial = ExpectedSigner.Parse("serialNumber: 1.3.6.1.4.1.21528.2.2.1.12345")!;
        Assert.True(bySerial.Matches(mine));
        Assert.False(bySerial.Matches(other));
        var byHash = ExpectedSigner.Parse(TestCertificates.Sha256(mine).ToUpperInvariant().Replace("SHA256:", "sha256:"))!;
        Assert.True(byHash.Matches(mine));
        Assert.False(byHash.Matches(other));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("sha256:12")]
    [InlineData("cn:Teszt")]
    public void UnknownOrEmptyIsNull(string? value) => Assert.Null(ExpectedSigner.Parse(value));
}

public class CertificateSelectorTests
{
    [Fact]
    public void KeepsValidSigningCertificatesThatMatch()
    {
        using var good = TestCertificates.Rsa("CN=A, SERIALNUMBER=1");
        using var expired = TestCertificates.Rsa("CN=B, SERIALNUMBER=1", DateTimeOffset.Now.AddDays(-1));
        using var caOnly = TestCertificates.Rsa("CN=C, SERIALNUMBER=1", usage: X509KeyUsageFlags.KeyCertSign);
        using var publicOnly = X509CertificateLoader.LoadCertificate(good.RawData);
        using var otherPerson = TestCertificates.Rsa("CN=D, SERIALNUMBER=2");
        var all = new X509Certificate2Collection(new[] { good, expired, caOnly, publicOnly, otherPerson });

        var found = CertificateSelector.Candidates(all, ExpectedSigner.Parse("serialNumber:1"), DateTime.Now);
        Assert.Equal([good], found);
        Assert.Equal(2, CertificateSelector.Candidates(all, null, DateTime.Now).Count);
    }
}

public class DigestSignerTests
{
    [Fact]
    public void RsaIsPkcs1OverTheDigest()
    {
        using var cert = TestCertificates.Rsa("CN=RSA");
        byte[] digest = SHA256.HashData("dokumentum"u8);
        byte[] sig = DigestSigner.Sign(cert, "SHA256", digest, IntPtr.Zero);
        using var pub = cert.GetRSAPublicKey()!;
        Assert.True(pub.VerifyHash(digest, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void EcIsDerEncoded()
    {
        using var cert = TestCertificates.Ec("CN=EC");
        byte[] digest = SHA256.HashData("dokumentum"u8);
        byte[] sig = DigestSigner.Sign(cert, "SHA256", digest, IntPtr.Zero);
        Assert.Equal(0x30, sig[0]);
        using var pub = cert.GetECDsaPublicKey()!;
        Assert.True(pub.VerifyHash(digest, sig, DSASignatureFormat.Rfc3279DerSequence));
    }

    [Fact]
    public void RefusesAWrongDigestLength()
    {
        using var cert = TestCertificates.Rsa("CN=RSA");
        Assert.Throws<BridgeException>(() => DigestSigner.Sign(cert, "SHA384", new byte[32], IntPtr.Zero));
    }
}
