using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge;

/// <summary>
/// The certificate the requester expects, as the sign-service checks it: sha256:&lt;hex of the DER&gt; or
/// serialNumber:&lt;the subject's serialNumber attribute&gt;.
/// </summary>
internal sealed record ExpectedSigner(string Value)
{
    private const string Sha256Prefix = "sha256:";
    private const string SerialPrefix = "serialNumber:";
    private const string SerialNumberOid = "2.5.4.5";

    /// <summary>Null for null or blank, or a form this program does not know (the service checks it anyway).</summary>
    public static ExpectedSigner? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }
        string v = s.Trim();
        if (v.StartsWith(Sha256Prefix, StringComparison.OrdinalIgnoreCase))
        {
            string hex = v[Sha256Prefix.Length..].Replace(" ", "").Replace(":", "").ToLowerInvariant();
            return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? new ExpectedSigner(Sha256Prefix + hex) : null;
        }
        if (v.StartsWith(SerialPrefix, StringComparison.OrdinalIgnoreCase) && v.Length > SerialPrefix.Length)
        {
            return new ExpectedSigner(SerialPrefix + v[SerialPrefix.Length..].Trim());
        }
        return null;
    }

    public bool Matches(X509Certificate2 cert)
    {
        if (Value.StartsWith(Sha256Prefix, StringComparison.Ordinal))
        {
            return Convert.ToHexStringLower(SHA256.HashData(cert.RawData)) == Value[Sha256Prefix.Length..];
        }
        string expected = Value[SerialPrefix.Length..];
        return SerialNumbers(cert).Contains(expected, StringComparer.Ordinal);
    }

    public static IEnumerable<string> SerialNumbers(X509Certificate2 cert)
    {
        foreach (var rdn in cert.SubjectName.EnumerateRelativeDistinguishedNames())
        {
            if (!rdn.HasMultipleElements && rdn.GetSingleElementType().Value == SerialNumberOid
                && rdn.GetSingleElementValue() is { } value)
            {
                yield return value;
            }
        }
    }
}
