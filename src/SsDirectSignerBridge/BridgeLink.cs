namespace SsDirectSignerBridge;

/// <summary>A sign-client://sign?service=...&amp;token=...[&amp;lang=en] link, as the web app opens it.</summary>
internal sealed record BridgeLink(Uri Service, string Token)
{
    public const string Scheme = "sign-client";

    public static BridgeLink Parse(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
        {
            throw new BridgeException(Loc.T("A hivatkozás nem aláírási link (sign-client://)."));
        }
        string? service = null, token = null;
        foreach (var (name, value) in Parameters(uri))
        {
            if (name == "service")
            {
                service = value;
            }
            else if (name == "token")
            {
                token = value;
            }
        }
        if (string.IsNullOrWhiteSpace(service) || string.IsNullOrWhiteSpace(token))
        {
            throw new BridgeException(Loc.T("Az aláírási linkből hiányzik a szolgáltatás címe vagy a token."));
        }
        if (!Uri.TryCreate(service, UriKind.Absolute, out var serviceUri)
            || (serviceUri.Scheme != Uri.UriSchemeHttps && serviceUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new BridgeException(Loc.T("Érvénytelen szolgáltatáscím az aláírási linkben: {0}", service));
        }
        return new BridgeLink(serviceUri, token.Trim());
    }

    /// <summary>The UI language the web app asked for (lang=hu|en), or null. Never throws: read before anything else.</summary>
    public static string? LanguageOf(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri)
            ? Parameters(uri).Where(p => p.Name == "lang").Select(p => p.Value).LastOrDefault()
            : null;

    private static IEnumerable<(string Name, string Value)> Parameters(Uri uri)
    {
        foreach (string part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq < 0)
            {
                continue;
            }
            // Browsers may hand over the link HTML-escaped (&amp;).
            yield return (part[..eq].Replace("amp;", "", StringComparison.Ordinal),
                Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' ')));
        }
    }
}

/// <summary>An error with a message for the user, in the UI language.</summary>
internal class BridgeException(string message, Exception? inner = null) : Exception(message, inner);
