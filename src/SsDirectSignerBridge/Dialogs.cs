namespace SsDirectSignerBridge;

internal static class Dialogs
{
    public static void Error(string message) =>
        MessageBox.Show(message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Error,
            MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);

    public static void Info(string message) =>
        MessageBox.Show(message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    /// <summary>Started without a link: install, reinstall or remove.</summary>
    public static int InstallDialog()
    {
        string? command = Installer.RegisteredCommand();
        bool installed = command is not null && command.Contains(Installer.InstalledExe, StringComparison.OrdinalIgnoreCase)
            && File.Exists(Installer.InstalledExe);
        string allowed = string.Join(Environment.NewLine, BridgeSettings.Load().AllowedServices.Select(u => "  " + u));
        if (installed && Installer.IsRunningInstalled)
        {
            var answer = MessageBox.Show(
                Loc.T("A helyi aláíró program ({0}) telepítve van. A webes felület aláírási gombja indítja el.", Program.Version)
                + $"{Environment.NewLine}{Environment.NewLine}{Loc.T("Engedélyezett aláíró oldalak:")}{Environment.NewLine}{allowed}"
                + $"{Environment.NewLine}{Environment.NewLine}{Loc.T("Eltávolítja a programot?")}",
                Program.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2);
            if (answer == DialogResult.Yes)
            {
                Installer.Uninstall();
                Info(Loc.T("A helyi aláíró program eltávolítva."));
            }
            return 0;
        }
        string what = installed
            ? Loc.T("A program most frissíti magát az Ön felhasználójának (rendszergazdai jog nem kell).")
            : Loc.T("A program most telepíti magát az Ön felhasználójának (rendszergazdai jog nem kell).");
        var install = MessageBox.Show(
            Loc.T("Ez a program a webes felületen indított személyes aláírásokat végzi a kártyával vagy az e-Szignó mobil aláírással (mTKSZ).")
            + $"{Environment.NewLine}{Environment.NewLine}{what}"
            + $"{Environment.NewLine}{Environment.NewLine}{Loc.T("Engedélyezett aláíró oldalak:")}{Environment.NewLine}{allowed}"
            + $"{Environment.NewLine}{Environment.NewLine}{Loc.T("Folytatja?")}",
            Program.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (install != DialogResult.Yes)
        {
            return 1;
        }
        Installer.Install();
        if (command is not null && !installed)
        {
            Log.Write("Replaced link registration: " + command);
        }
        Info(Loc.T("A telepítés kész. Az aláírást a webes felületen indíthatja; a böngésző az első alkalommal rákérdez, megnyithatja-e a helyi aláíró programot."));
        return 0;
    }
}
