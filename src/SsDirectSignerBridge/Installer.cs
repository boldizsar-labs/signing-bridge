using System.Diagnostics;
using Microsoft.Win32;

namespace SsDirectSignerBridge;

/// <summary>
/// Per-user install without admin rights: the exe in %LOCALAPPDATA%\Programs\ss-direct-signer-bridge, the
/// sign-client:// link and an entry in Apps (uninstall). Replaces an earlier registration of the link (the Java
/// sign-client).
/// </summary>
internal static class Installer
{
    private const string ProtocolKey = @"Software\Classes\" + BridgeLink.Scheme;
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ss-direct-signer-bridge";
    public const string ExeName = "ss-direct-signer-bridge.exe";

    public static string InstalledExe => Path.Combine(Paths.InstallDirectory, ExeName);

    public static bool IsRunningInstalled =>
        string.Equals(Path.GetFullPath(Environment.ProcessPath ?? ""), Path.GetFullPath(InstalledExe),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>The command the link opens, or null if the link is not registered.</summary>
    public static string? RegisteredCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ProtocolKey + @"\shell\open\command");
        return key?.GetValue(null) as string;
    }

    public static void Install()
    {
        string source = Environment.ProcessPath ?? throw new BridgeException(Loc.T("A program helye nem állapítható meg."));
        Directory.CreateDirectory(Paths.InstallDirectory);
        if (!IsRunningInstalled)
        {
            File.Copy(source, InstalledExe, overwrite: true);
            // A bridge.json next to the installer comes along (settings for an organisation).
            string settings = Path.Combine(Path.GetDirectoryName(source)!, BridgeSettings.FileName);
            if (File.Exists(settings))
            {
                File.Copy(settings, Path.Combine(Paths.InstallDirectory, BridgeSettings.FileName), overwrite: true);
            }
        }
        using (var key = Registry.CurrentUser.CreateSubKey(ProtocolKey))
        {
            key.SetValue(null, "URL:sign-client");
            key.SetValue("URL Protocol", "");
        }
        using (var key = Registry.CurrentUser.CreateSubKey(ProtocolKey + @"\DefaultIcon"))
        {
            key.SetValue(null, $"\"{InstalledExe}\",0");
        }
        using (var key = Registry.CurrentUser.CreateSubKey(ProtocolKey + @"\shell\open\command"))
        {
            key.SetValue(null, $"\"{InstalledExe}\" \"%1\"");
        }
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", Loc.T("ss-direct-signer-bridge (helyi aláíró)"));
            key.SetValue("DisplayVersion", Program.Version);
            key.SetValue("Publisher", "ss-direct-signer");
            key.SetValue("DisplayIcon", InstalledExe);
            key.SetValue("InstallLocation", Paths.InstallDirectory);
            key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
        }
        Log.Write($"Installed {Program.Version} to {Paths.InstallDirectory}");
    }

    public static void Uninstall()
    {
        Registry.CurrentUser.DeleteSubKeyTree(ProtocolKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        Log.Write("Uninstalled");
        if (Directory.Exists(Paths.InstallDirectory))
        {
            // The running exe cannot delete itself: a short-lived cmd does it after this process exits.
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c timeout /t 2 /nobreak > nul & rmdir /s /q \"{Paths.InstallDirectory}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            });
        }
    }
}
