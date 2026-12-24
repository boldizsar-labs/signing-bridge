using System.Reflection;
using System.Text.Json;

namespace SsDirectSignerBridge;

/// <summary>
/// The services the program signs for. Without a confirmation window this is what stops a link from a foreign
/// server: such a server would get the user's signature over data of its choice. Default: the AllowedServices build
/// property; bridge.json in the program's folder or in %LOCALAPPDATA%\ss-direct-signer-bridge replaces it:
/// <c>{ "allowedServices": ["https://sign-host:8098"] }</c>.
/// </summary>
internal sealed class BridgeSettings
{
    public const string FileName = "bridge.json";

    public IReadOnlyList<Uri> AllowedServices { get; }

    public BridgeSettings(IEnumerable<string> allowed)
    {
        AllowedServices = allowed
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Select(s => new Uri(s.TrimEnd('/'), UriKind.Absolute))
            .ToList();
    }

    public static BridgeSettings Load()
    {
        foreach (string dir in new[] { AppContext.BaseDirectory, Paths.DataDirectory })
        {
            string file = Path.Combine(dir, FileName);
            if (File.Exists(file))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (doc.RootElement.TryGetProperty("allowedServices", out var list))
                {
                    return new BridgeSettings(list.EnumerateArray().Select(e => e.GetString() ?? ""));
                }
            }
        }
        string built = typeof(BridgeSettings).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "AllowedServices")?.Value ?? "";
        return new BridgeSettings(built.Split(',', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Same scheme, host and port as an allowed service, and its path or below.</summary>
    public bool IsAllowed(Uri service)
    {
        foreach (var allowed in AllowedServices)
        {
            if (string.Equals(allowed.Scheme, service.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(allowed.IdnHost, service.IdnHost, StringComparison.OrdinalIgnoreCase)
                && allowed.Port == service.Port)
            {
                string basePath = allowed.AbsolutePath.TrimEnd('/');
                string path = service.AbsolutePath.TrimEnd('/');
                if (path.Equals(basePath, StringComparison.Ordinal) || path.StartsWith(basePath + "/", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        return false;
    }
}

internal static class Paths
{
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ss-direct-signer-bridge");

    public static string InstallDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ss-direct-signer-bridge");
}
