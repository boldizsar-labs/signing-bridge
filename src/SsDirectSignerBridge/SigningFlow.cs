using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SsDirectSignerBridge;

/// <summary>What the flow shows the user; WinForms in the program, a fake in the tests.</summary>
internal interface IBridgeUi
{
    /// <summary>The request has arrived: service, documents, expiry and expected signer.</summary>
    void ShowRequest(SessionView request);

    /// <summary>The certificate the flow selected for this request.</summary>
    void SetCertificate(X509Certificate2 certificate);

    void Progress(string message);

    void SetCompleted(FlowResult result);

    void SetError(string message);

    /// <summary>The bridge window's handle, used as the parent of CNG key prompts.</summary>
    IntPtr ParentWindowHandle { get; }

    /// <summary>The user's choice among several matching certificates, or null if cancelled.</summary>
    X509Certificate2? Choose(IReadOnlyList<X509Certificate2> candidates, string documents);
}

internal enum FlowResult
{
    Signed,
    Rejected,
}

/// <summary>
/// One run for a link: the confirmation happened in the browser, so the program chooses the certificate by the
/// expected signer and signs without asking, except for a choice among several certificates. The PIN, or the
/// approval on the phone (mTKSZ), is asked by the key's own software.
/// </summary>
internal sealed class SigningFlow(
    ApprovalClient client,
    Func<X509Certificate2Collection> certificates,
    IBridgeUi ui,
    TimeProvider time,
    TimeSpan poll)
{
    private const int ErrorCancelled = unchecked((int)0x800704C7);
    private const int ScardCancelledByUser = unchecked((int)0x8010006E);
    private const int ScardCancelled = unchecked((int)0x80100002);

    public async Task<FlowResult> RunAsync(CancellationToken ct)
    {
        var view = await client.GetAsync(ct);
        ui.ShowRequest(view);
        string documents = DocumentList(view.Documents);
        if (view.State is SessionView.Signed or SessionView.Failed)
        {
            throw new BridgeException(Loc.T("Ez az aláírási kérés már lezárult."));
        }
        ui.Progress(Loc.T("Aláírás előkészítése: {0}", documents));

        var cert = await ChooseAsync(view, documents, ct);
        if (cert is null)
        {
            ui.SetCompleted(FlowResult.Rejected);
            return FlowResult.Rejected;
        }
        ui.SetCertificate(cert);
        Log.Write($"Certificate: {cert.Subject}, {cert.Thumbprint}");

        if (view.State == SessionView.WaitingCertificate)
        {
            view = await client.SendCertificateAsync(CertificateSelector.Chain(cert).Select(c => c.RawData), ct);
        }
        while (view.State != SessionView.WaitingSignature)
        {
            if (view.State == SessionView.Failed)
            {
                throw new BridgeException(Loc.T("A szolgáltatás nem fogadta el a tanúsítványt."));
            }
            if (time.GetUtcNow() > view.ExpiresAt)
            {
                throw new BridgeException(Loc.T("Lejárt a határidő, mielőtt a szolgáltatás előkészítette a dokumentumokat."));
            }
            await Task.Delay(poll, time, ct);
            view = await client.GetAsync(ct);
        }

        var toSign = view.ToSign ?? [];
        if (toSign.Count == 0)
        {
            throw new BridgeException(Loc.T("A szolgáltatás nem küldött aláírandó dokumentumot."));
        }
        if (toSign.FirstOrDefault(t => !DigestSigner.Supports(cert, t.Mechanism)) is { } unsupported)
        {
            await RejectQuietlyAsync("Unsupported signature mechanism " + unsupported.Mechanism, ct);
            throw new BridgeException(Loc.T("A szolgáltatás {0} eljárást kér, ez nem illik a tanúsítvány kulcsához.",
                unsupported.Mechanism));
        }
        ui.Progress(toSign.Count == 1
            ? Loc.T("Aláírás: {0}. Ha a kártya PIN-t kér, vagy a mobilon jóváhagyást, adja meg.", toSign[0].Name)
            : Loc.T("{0} dokumentum aláírása. Ha a kártya PIN-t kér, vagy a mobilon jóváhagyást, adja meg.", toSign.Count));
        var values = new List<byte[]>();
        // Read on this (UI) thread: the window handle is a control property.
        IntPtr parentWindow = ui.ParentWindowHandle;
        try
        {
            foreach (var t in toSign)
            {
                values.Add(await Task.Run(() => DigestSigner.Sign(cert, t.DigestAlgorithm,
                    Convert.FromBase64String(t.Digest), parentWindow), ct));
            }
        }
        catch (CryptographicException e) when (IsCancel(e))
        {
            await RejectQuietlyAsync("Cancelled at the key (PIN or approval)", ct);
            ui.SetCompleted(FlowResult.Rejected);
            return FlowResult.Rejected;
        }
        catch (CryptographicException e)
        {
            await RejectQuietlyAsync("Signing failed in the local program: " + e.Message, ct);
            throw new BridgeException(Loc.T("Az aláírás nem sikerült a kulccsal: {0}", e.Message), e);
        }
        await client.SendSignaturesAsync(values, ct);
        ui.SetCompleted(FlowResult.Signed);
        return FlowResult.Signed;
    }

    private async Task<X509Certificate2?> ChooseAsync(SessionView view, string documents, CancellationToken ct)
    {
        var expected = ExpectedSigner.Parse(view.ExpectedSigner);
        var candidates = CertificateSelector.Candidates(certificates(), expected, time.GetUtcNow().LocalDateTime);
        if (view.State == SessionView.WaitingSignature)
        {
            // A rerun after the certificate was sent: the service only accepts signatures of that one.
            candidates = CertificateSelector.PreferSubject(candidates, view.Signer);
        }
        if (candidates.Count == 1)
        {
            return candidates[0];
        }
        if (candidates.Count == 0)
        {
            await RejectQuietlyAsync("No matching certificate on the computer", ct);
            throw new BridgeException(expected is null
                ? Loc.T("Ezen a gépen nincs aláírásra alkalmas tanúsítvány. Csatlakoztassa a kártyát, vagy ellenőrizze a Cert Manager programot.")
                : Loc.T("Ezen a gépen nincs meg a beállított tanúsítvány ({0}). Csatlakoztassa a kártyát, vagy ellenőrizze a Cert Manager programot, majd indítsa újra az aláírást a webes felületen.", expected.Value));
        }
        var chosen = ui.Choose(candidates, documents);
        if (chosen is null)
        {
            await RejectQuietlyAsync("Declined in the local signing program", ct);
        }
        return chosen;
    }

    private async Task RejectQuietlyAsync(string reason, CancellationToken ct)
    {
        try
        {
            await client.RejectAsync(reason, ct);
        }
        catch (Exception e) when (e is BridgeException or HttpRequestException)
        {
            Log.Write("Reject failed: " + e.Message);
        }
    }

    private static bool IsCancel(CryptographicException e) =>
        e.HResult is ErrorCancelled or ScardCancelledByUser or ScardCancelled
        || e.InnerException is CryptographicException { HResult: ErrorCancelled or ScardCancelledByUser or ScardCancelled };

    public static string DocumentList(IReadOnlyList<string> documents) =>
        documents.Count <= 3 ? string.Join(", ", documents) : Loc.T("{0} és még {1}", string.Join(", ", documents.Take(3)), documents.Count - 3);
}
