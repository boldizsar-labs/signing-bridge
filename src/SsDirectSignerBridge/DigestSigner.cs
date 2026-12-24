using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge;

/// <summary>
/// Signs the digests the service prepared, with the key behind the certificate (CNG: card, KSP, software key). The
/// value is what the service's mechanism gives: PKCS#1 v1.5 for RSA (NONEwithRSA over the DigestInfo is the same as
/// signing the hash), DER-encoded ECDSA (NONEwithECDSA).
/// </summary>
internal static class DigestSigner
{
    /// <summary>Whether the mechanism the service asks for is the one this program uses for the key type.</summary>
    public static bool Supports(X509Certificate2 cert, string mechanism)
    {
        using var rsa = cert.GetRSAPublicKey();
        if (rsa is not null)
        {
            return mechanism == "NONEwithRSA";
        }
        using var ec = cert.GetECDsaPublicKey();
        return ec is not null && mechanism == "NONEwithECDSA";
    }

    public static byte[] Sign(X509Certificate2 cert, string digestAlgorithm, byte[] digest, IntPtr parentWindow)
    {
        var hash = HashAlgorithm(digestAlgorithm);
        if (digest.Length != HashLength(hash))
        {
            throw new BridgeException(Loc.T("A szolgáltatás {0} lenyomata hibás hosszúságú.", digestAlgorithm));
        }
        using (var rsa = cert.GetRSAPrivateKey())
        {
            if (rsa is not null)
            {
                if (rsa is RSACng rsaCng)
                {
                    SetParentWindow(rsaCng.Key, parentWindow);
                }
                return rsa.SignHash(digest, hash, RSASignaturePadding.Pkcs1);
            }
        }
        using (var ec = cert.GetECDsaPrivateKey())
        {
            if (ec is not null)
            {
                if (ec is ECDsaCng ecCng)
                {
                    SetParentWindow(ecCng.Key, parentWindow);
                }
                return ec.SignHash(digest, DSASignatureFormat.Rfc3279DerSequence);
            }
        }
        throw new BridgeException(Loc.T("A tanúsítvány kulcsa nem RSA vagy EC, ezzel nem lehet aláírni."));
    }

    /// <summary>
    /// Makes the CNG/KSP PIN or key-access dialog a child of the bridge window. Best effort: some
    /// providers (e.g. legacy CSP-backed cards) do not support the property.
    /// </summary>
    private static void SetParentWindow(CngKey key, IntPtr parentWindow)
    {
        if (parentWindow == IntPtr.Zero)
        {
            return;
        }
        try
        {
            key.ParentWindowHandle = parentWindow;
        }
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException or InvalidOperationException)
        {
            // The key provider does not support a parent window; the signature can still proceed.
        }
    }

    /// <summary>DSS digest algorithm names, as the service sends them (SHA256, SHA384, SHA512).</summary>
    public static HashAlgorithmName HashAlgorithm(string name) => name.ToUpperInvariant().Replace("-", "") switch
    {
        "SHA256" => HashAlgorithmName.SHA256,
        "SHA384" => HashAlgorithmName.SHA384,
        "SHA512" => HashAlgorithmName.SHA512,
        _ => throw new BridgeException(Loc.T("Nem támogatott lenyomat-algoritmus: {0}", name)),
    };

    private static int HashLength(HashAlgorithmName hash) =>
        hash == HashAlgorithmName.SHA256 ? 32 : hash == HashAlgorithmName.SHA384 ? 48 : 64;
}
