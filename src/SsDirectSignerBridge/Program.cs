using System.Reflection;
using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge;

internal static class Program
{
    public static string Title => Loc.T("Helyi aláíró");

    public static string Version =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "?";

    /// <summary>
    /// A sign-client:// link: sign. --install, --uninstall: quietly. No argument: the install dialog. For tests,
    /// --pfx FILE takes the key from a PKCS#12 file (password in SIGN_BRIDGE_PFX_PASSWORD) instead of the store.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string? link = args.FirstOrDefault(a => a.StartsWith(BridgeLink.Scheme + ":", StringComparison.OrdinalIgnoreCase));
        Loc.Choose(link is null ? null : BridgeLink.LanguageOf(link));
        try
        {
            if (args.Contains("--uninstall"))
            {
                Installer.Uninstall();
                if (!args.Contains("--quiet"))
                {
                    Dialogs.Info(Loc.T("A helyi aláíró program eltávolítva."));
                }
                return 0;
            }
            if (args.Contains("--install"))
            {
                Installer.Install();
                return 0;
            }
            if (link is null)
            {
                return Dialogs.InstallDialog();
            }
            string? pfx = Option(args, "--pfx");
            Func<X509Certificate2Collection> certificates = pfx is null
                ? CertificateSelector.FromWindowsStore
                : () => X509CertificateLoader.LoadPkcs12CollectionFromFile(pfx,
                    Environment.GetEnvironmentVariable("SIGN_BRIDGE_PFX_PASSWORD"), X509KeyStorageFlags.EphemeralKeySet);
            using var context = new TrayContext(link, certificates);
            Application.Run(context);
            return context.ExitCode;
        }
        catch (Exception e)
        {
            Log.Write("Fatal: " + e);
            Dialogs.Error(e is BridgeException ? e.Message : Loc.T("Váratlan hiba: {0}", e.Message));
            return 1;
        }
    }

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
