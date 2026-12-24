using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge.Tests;

internal static class TestCertificates
{
    public static X509Certificate2 Rsa(string subject, DateTimeOffset? notAfter = null,
        X509KeyUsageFlags usage = X509KeyUsageFlags.NonRepudiation | X509KeyUsageFlags.DigitalSignature)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        var end = notAfter ?? DateTimeOffset.Now.AddYears(1);
        return req.CreateSelfSigned(end.AddYears(-2), end);
    }

    public static X509Certificate2 Ec(string subject)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.NonRepudiation, true));
        return req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
    }

    public static string Sha256(X509Certificate2 cert) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(cert.RawData));
}
