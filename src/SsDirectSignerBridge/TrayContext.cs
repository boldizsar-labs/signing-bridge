using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge;

/// <summary>
/// One signing run: a persistent signing window, a tray icon while the user works elsewhere, and the
/// notifications for completion/error when the window is hidden.
/// </summary>
internal sealed class TrayContext : ApplicationContext, IBridgeUi
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);
    private readonly NotifyIcon _icon;
    private readonly SigningForm _form;
    private readonly CancellationTokenSource _cts = new();
    private readonly SynchronizationContext _ui;
    private ApprovalClient? _client;

    public int ExitCode { get; private set; } = 1;

    public TrayContext(string link, Func<X509Certificate2Collection> certificates)
    {
        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }
        _ui = SynchronizationContext.Current!;

        _icon = new NotifyIcon
        {
            Icon = TrayIcon(),
            Text = Program.Title,
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };
        _icon.DoubleClick += (_, _) => RestoreForm();

        _form = new SigningForm();
        _form.CancelRequested += (_, _) => RequestCancel();
        _form.TrayRequested += (_, _) =>
        {
            _form.Hide();
            Notify(Loc.T("A helyi aláíró a tálcán fut tovább."), ToolTipIcon.Info);
        };
        _form.FormClosed += (_, _) =>
        {
            _icon.Visible = false;
            ExitThread();
        };
        MainForm = _form;

        _form.Shown += async (_, _) => await RunAsync(link, certificates);
        _form.Show();
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.T("Megnyitás"), null, (_, _) => RestoreForm());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("Kilépés"), null, (_, _) => _form.Close());
        return menu;
    }

    private void RestoreForm()
    {
        if (_form.IsDisposed)
        {
            return;
        }
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized)
        {
            _form.WindowState = FormWindowState.Normal;
        }
        _form.Activate();
        _form.BringToFront();
    }

    private void RequestCancel()
    {
        if (_cts.IsCancellationRequested)
        {
            return;
        }
        _form.MarkCancelling();
        _cts.Cancel();
    }

    private async Task RunAsync(string link, Func<X509Certificate2Collection> certificates)
    {
        try
        {
            var parsed = BridgeLink.Parse(link);
            _form.SetService(parsed.Service);
            Log.Write($"Start {Program.Version}: {parsed.Service}");
            var settings = BridgeSettings.Load();
            if (!settings.IsAllowed(parsed.Service))
            {
                Log.Write("Refused service " + parsed.Service);
                throw new BridgeException(Loc.T("Ez a program nem ír alá ennek a szolgáltatásnak: {0}.", parsed.Service.Authority)
                    + Environment.NewLine
                    + Loc.T("Ha ez az Ön szervezetének aláíró oldala, kérje a rendszergazdát, hogy vegye fel az engedélyezett címek közé."));
            }
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            _client = new ApprovalClient(http, parsed.Service, parsed.Token);
            var flow = new SigningFlow(_client, certificates, this, TimeProvider.System, Poll);
            var result = await flow.RunAsync(_cts.Token);
            ExitCode = result == FlowResult.Signed ? 0 : 1;
            if (!_form.Visible)
            {
                Notify(result == FlowResult.Signed
                        ? Loc.T("Az aláírás elkészült. Az eredményt a webes felület mutatja.")
                        : Loc.T("Az aláírás megszakítva."),
                    result == FlowResult.Signed ? ToolTipIcon.Info : ToolTipIcon.Warning);
            }
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            ExitCode = 1;
            await RejectAsync("Cancelled in the local signing program");
            _form.SetCompleted(FlowResult.Rejected);
            if (!_form.Visible)
            {
                Notify(Loc.T("Az aláírás megszakítva."), ToolTipIcon.Warning);
            }
        }
        catch (Exception e)
        {
            Log.Write("Error: " + e);
            ExitCode = 1;
            string message = e is BridgeException ? e.Message : Loc.T("Váratlan hiba: {0}", e.Message);
            _form.SetError(message);
            if (!_form.Visible)
            {
                Notify(message, ToolTipIcon.Error);
            }
        }
    }

    private async Task RejectAsync(string reason)
    {
        if (_client is null)
        {
            return;
        }
        try
        {
            await _client.RejectAsync(reason, CancellationToken.None);
        }
        catch (Exception e) when (e is BridgeException or HttpRequestException)
        {
            Log.Write("Reject failed: " + e.Message);
        }
    }

    public void ShowRequest(SessionView request) => _form.ShowRequest(request);

    public void SetCertificate(X509Certificate2 certificate) => _form.SetCertificate(certificate);

    public void SetCompleted(FlowResult result) => _form.SetCompleted(result);

    public void SetError(string message) => _form.SetError(message);

    public IntPtr ParentWindowHandle => _form.Handle;

    public void Progress(string message)
    {
        Log.Write("Progress: " + message);
        _form.SetProgress(message);
    }

    public X509Certificate2? Choose(IReadOnlyList<X509Certificate2> candidates, string documents)
    {
        X509Certificate2? chosen = null;
        _ui.Send(_ =>
        {
            var collection = new X509Certificate2Collection(candidates.ToArray());
            var picked = X509Certificate2UI.SelectFromCollection(collection, Program.Title,
                Loc.T("Több tanúsítvány is megfelel. Melyikkel írja alá? ({0})", documents), X509SelectionFlag.SingleSelection);
            chosen = picked.Count == 1 ? picked[0] : null;
        }, null);
        return chosen;
    }

    /// <summary>The small size of the icon (16-24 px by DPI), drawn for that size, not the exe's 32 px scaled down.</summary>
    private static Icon TrayIcon()
    {
        using var stream = typeof(TrayContext).Assembly.GetManifestResourceStream("app.ico");
        return stream is null ? SystemIcons.Shield : new Icon(stream, SystemInformation.SmallIconSize);
    }

    private void Notify(string text, ToolTipIcon icon)
    {
        _icon.BalloonTipTitle = Program.Title;
        _icon.BalloonTipText = text.Length > 250 ? text[..250] : text;
        _icon.BalloonTipIcon = icon;
        _icon.ShowBalloonTip(5000);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts.Dispose();
            _icon.Dispose();
            _form.Dispose();
        }
        base.Dispose(disposing);
    }
}
