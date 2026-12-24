using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge;

/// <summary>Signing certificates of the user, and the ones the requester expects among them.</summary>
internal static class CertificateSelector
{
    /// <summary>The current user's personal store: cards and the e-Szigno Cert Manager KSP show up here.</summary>
    public static X509Certificate2Collection FromWindowsStore()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        return store.Certificates;
    }

    /// <summary>With a private key, valid now, usable for signatures, and matching expected if given.</summary>
    public static List<X509Certificate2> Candidates(X509Certificate2Collection all, ExpectedSigner? expected,
        DateTime now)
    {
        var found = new List<X509Certificate2>();
        foreach (var cert in all)
        {
            if (!cert.HasPrivateKey || now < cert.NotBefore || now > cert.NotAfter || !CanSign(cert))
            {
                continue;
            }
            if (expected is null || expected.Matches(cert))
            {
                found.Add(cert);
            }
        }
        return found;
    }

    private static bool CanSign(X509Certificate2 cert)
    {
        var usage = cert.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        return usage is null || (usage.KeyUsages & (X509KeyUsageFlags.DigitalSignature
            | X509KeyUsageFlags.NonRepudiation)) != 0;
    }

    /// <summary>
    /// The candidates whose subject is the given RFC 2253 name, or all of them if none is (the service's notation
    /// may differ, e.g. hex for unusual attributes); the service checks the signatures anyway.
    /// </summary>
    public static List<X509Certificate2> PreferSubject(List<X509Certificate2> candidates, string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return candidates;
        }
        string wanted = NormalizeName(subject);
        var matching = candidates.Where(c => NormalizeName(c.Subject) == wanted).ToList();
        return matching.Count > 0 ? matching : candidates;
    }

    private static string NormalizeName(string name) =>
        string.Join(",", name.Split(',').Select(p => p.Trim())).ToUpperInvariant();

    /// <summary>The certificate first, then its issuers as far as the machine knows them.</summary>
    public static List<X509Certificate2> Chain(X509Certificate2 cert)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllFlags;
        chain.Build(cert);
        var list = chain.ChainElements.Select(e => e.Certificate).ToList();
        if (list.Count == 0 || !list[0].RawDataMemory.Span.SequenceEqual(cert.RawDataMemory.Span))
        {
            list.Insert(0, cert);
        }
        return list;
    }

    public static string Describe(X509Certificate2 cert) =>
        Loc.T("{0} ({1}, lejár: {2})", cert.GetNameInfo(X509NameType.SimpleName, false),
            cert.GetNameInfo(X509NameType.SimpleName, true), cert.NotAfter.ToString("yyyy.MM.dd"));
}
