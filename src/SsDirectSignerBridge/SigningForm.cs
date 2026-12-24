using System.Drawing;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Forms;

namespace SsDirectSignerBridge;

/// <summary>
/// The persistent window of one signing run. It shows the request, the documents, the certificate and the
/// progress, and keeps that information visible after the tray balloon would have disappeared.
/// </summary>
internal sealed class SigningForm : Form
{
    private static readonly Color InfoColor = Color.FromArgb(30, 64, 175);
    private static readonly Color SuccessColor = Color.FromArgb(22, 101, 52);
    private static readonly Color WarningColor = Color.FromArgb(146, 64, 14);
    private static readonly Color ErrorColor = Color.FromArgb(153, 27, 27);

    private readonly Label _service = new()
    {
        AutoSize = false,
        Height = 20,
        Dock = DockStyle.Fill,
        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
        Text = Loc.T("Szolgáltatás: kapcsolódás...")
    };

    private readonly Label _description = new()
    {
        AutoSize = false,
        Height = 20,
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        ForeColor = Color.FromArgb(100, 116, 139)
    };

    private readonly Label _status = new()
    {
        AutoSize = false,
        Height = 32,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
        ForeColor = InfoColor,
        Text = Loc.T("Kapcsolódás a szolgáltatáshoz...")
    };

    private readonly ListView _documents = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = true,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        Margin = new Padding(0, 8, 0, 8)
    };

    private readonly Label _expiry = new()
    {
        AutoSize = false,
        Height = 20,
        Dock = DockStyle.Fill,
        ForeColor = Color.FromArgb(100, 116, 139),
        Text = Loc.T("Lejárat: —")
    };

    private readonly Label _expectedSigner = new()
    {
        AutoSize = false,
        Height = 20,
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        ForeColor = Color.FromArgb(100, 116, 139)
    };

    private readonly Label _certificate = new()
    {
        AutoSize = false,
        Height = 20,
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        ForeColor = Color.FromArgb(100, 116, 139),
        Text = Loc.T("Tanúsítvány: még nincs kiválasztva")
    };

    private readonly Label _progress = new()
    {
        AutoSize = false,
        Height = 44,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.TopLeft,
        ForeColor = Color.FromArgb(71, 85, 105),
        Text = Loc.T("A szolgáltatás válaszára várunk...")
    };

    private readonly Button _cancel = new()
    {
        Text = Loc.T("Művelet megszakítása"),
        AutoSize = true,
        Padding = new Padding(10, 4, 10, 4)
    };

    private readonly Button _minimize = new()
    {
        Text = Loc.T("Tálcára"),
        AutoSize = true,
        Padding = new Padding(10, 4, 10, 4)
    };

    private readonly Button _close = new()
    {
        Text = Loc.T("Bezárás"),
        AutoSize = true,
        Padding = new Padding(10, 4, 10, 4),
        Enabled = false
    };

    private readonly System.Windows.Forms.Timer _expiryTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _autoCloseTimer = new() { Interval = 15000 };
    private DateTimeOffset _expiresAt;
    private bool _flowActive;
    private bool _closeAfterCancel;

    public event EventHandler? CancelRequested;
    public event EventHandler? TrayRequested;

    public SigningForm()
    {
        Text = Loc.T("Helyi aláíró");
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(700, 570);
        MinimumSize = new Size(560, 440);
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9F);
        Padding = new Padding(16);

        using (var stream = typeof(SigningForm).Assembly.GetManifestResourceStream("app.ico"))
        {
            if (stream is not null)
            {
                Icon = new Icon(stream);
            }
        }

        _documents.Columns.Add(Loc.T("Dokumentum"), 620);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 0)
        };
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_minimize);
        buttons.Controls.Add(_cancel);

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9
        };
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(_service, 0, 0);
        table.Controls.Add(_description, 0, 1);
        table.Controls.Add(_status, 0, 2);
        table.Controls.Add(_documents, 0, 3);
        table.Controls.Add(_expiry, 0, 4);
        table.Controls.Add(_expectedSigner, 0, 5);
        table.Controls.Add(_certificate, 0, 6);
        table.Controls.Add(_progress, 0, 7);
        table.Controls.Add(buttons, 0, 8);
        Controls.Add(table);

        _cancel.Click += (_, _) =>
        {
            if (_flowActive)
            {
                CancelRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _minimize.Click += (_, _) => TrayRequested?.Invoke(this, EventArgs.Empty);
        _close.Click += (_, _) => Close();

        _expiryTimer.Tick += (_, _) => UpdateExpiry();
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };
    }

    public void SetService(Uri service) => OnUi(() =>
    {
        _service.Text = Loc.T("Szolgáltatás: {0}", service.Authority);
    });

    public void ShowRequest(SessionView request) => OnUi(() =>
    {
        _description.Text = string.IsNullOrWhiteSpace(request.Description) ? "" : request.Description;
        _documents.BeginUpdate();
        _documents.Items.Clear();
        foreach (string document in request.Documents)
        {
            _documents.Items.Add(new ListViewItem(document));
        }
        _documents.EndUpdate();

        _expiresAt = request.ExpiresAt;
        _expiryTimer.Start();
        UpdateExpiry();

        _expectedSigner.Text = string.IsNullOrWhiteSpace(request.ExpectedSigner)
            ? ""
            : Loc.T("Várt aláíró: {0}", request.ExpectedSigner);
        _certificate.Text = Loc.T("Tanúsítvány: még nincs kiválasztva");
        _status.Text = Loc.T("Dokumentumok betöltve.");
        _status.ForeColor = InfoColor;
        _progress.Text = Loc.T("A szolgáltatás előkészíti a dokumentumokat...");
        _flowActive = true;
        _closeAfterCancel = false;
        _cancel.Enabled = true;
        _close.Enabled = false;
        _autoCloseTimer.Stop();
    });

    public void SetCertificate(X509Certificate2 certificate) => OnUi(() =>
    {
        _certificate.Text = Loc.T("Tanúsítvány: {0}", CertificateSelector.Describe(certificate));
    });

    public void SetProgress(string message) => OnUi(() =>
    {
        _progress.Text = message;
    });

    public void MarkCancelling() => OnUi(() =>
    {
        _status.Text = Loc.T("Megszakítás...");
        _status.ForeColor = WarningColor;
        _progress.Text = Loc.T("A művelet megszakítása folyamatban...");
        _cancel.Enabled = false;
    });

    public void SetCompleted(FlowResult result) => OnUi(() =>
    {
        _expiryTimer.Stop();
        _flowActive = false;
        _cancel.Enabled = false;
        _close.Enabled = true;

        if (result == FlowResult.Signed)
        {
            _status.Text = Loc.T("Sikeres aláírás.");
            _status.ForeColor = SuccessColor;
            _progress.Text = Loc.T("Az aláírás elkészült. A böngészőben folytathatja.");
            if (Visible)
            {
                _autoCloseTimer.Start();
            }
        }
        else
        {
            _status.Text = Loc.T("Az aláírás megszakítva.");
            _status.ForeColor = WarningColor;
            _progress.Text = Loc.T("A művelet megszakítva. A böngészőben újraindíthatja.");
        }

        if (_closeAfterCancel)
        {
            _closeAfterCancel = false;
            Close();
        }
    });

    public void SetError(string message) => OnUi(() =>
    {
        _expiryTimer.Stop();
        _autoCloseTimer.Stop();
        _flowActive = false;
        _cancel.Enabled = false;
        _close.Enabled = true;
        _status.Text = Loc.T("Hiba történt.");
        _status.ForeColor = ErrorColor;
        _progress.Text = message;

        if (_closeAfterCancel)
        {
            _closeAfterCancel = false;
            Close();
        }
    });

    private void UpdateExpiry()
    {
        TimeSpan remaining = _expiresAt - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            _expiry.Text = Loc.T("Lejárat: lejárt");
            _expiry.ForeColor = ErrorColor;
            return;
        }

        string text = remaining.TotalHours >= 1
            ? $"{(int)remaining.TotalHours}:{remaining.Minutes:00}:{remaining.Seconds:00}"
            : $"{remaining.Minutes:00}:{remaining.Seconds:00}";
        _expiry.Text = Loc.T("Lejárat: {0}", text);
        _expiry.ForeColor = Color.FromArgb(100, 116, 139);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_flowActive && e.CloseReason is not CloseReason.ApplicationExitCall and not CloseReason.WindowsShutDown)
        {
            DialogResult answer = MessageBox.Show(
                this,
                Loc.T("Az aláírás folyamatban van. Megszakítja?"),
                Program.Title,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _closeAfterCancel = true;
            _cancel.Enabled = false;
            _status.Text = Loc.T("Megszakítás...");
            _status.ForeColor = WarningColor;
            _progress.Text = Loc.T("A művelet megszakítása folyamatban...");
            CancelRequested?.Invoke(this, EventArgs.Empty);
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }

    private void OnUi(Action action)
    {
        if (IsDisposed)
        {
            return;
        }
        if (InvokeRequired)
        {
            BeginInvoke(action);
        }
        else
        {
            action();
        }
    }
}
