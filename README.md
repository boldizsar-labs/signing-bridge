# Direct Signer Bridge

A small Windows program that signs with the user's own key for the
[Direct Signer](https://github.com/boldizsar-labs/signing-web) web application. .NET 9, Windows Forms, one
self-contained exe. The UI is in Hungarian and English.

A browser cannot use a key in the Windows certificate store for signing documents. The Bridge fills this gap: it
receives digests, signs them with the user's key and sends the signature values back. It never receives the
documents.

The design of the whole system is in the [project write-up](https://github.com/boldizsar-labs/signing-case-study).
The signing service behind the web application is not public. This is a portfolio project, and it has only been
used with test certificates.

## How it works

1. The web application opens a `sign-client://sign?service=...&token=...` link, which starts the program. A window
   shows the service, the documents, the deadline and the progress.
2. The program checks the service against its list of allowed services. A link to any other service ends with an
   error, and nothing is signed.
3. It looks in the user's Personal certificate store for a valid signing certificate that matches the expected
   signer (`serialNumber:...` or `sha256:...`). One match is used without a question. With several, the user
   chooses. With none, the request is rejected.
4. It sends the certificate chain, waits until the service has prepared the documents, signs the digests through
   CNG (RSA PKCS#1 v1.5 or ECDSA) and sends the values.
5. The PIN or the approval on the phone is requested by the key's own software. If the user cancels there or in
   the window, the request is rejected.

## Supported keys

Any RSA or EC key that Windows offers through the certificate store.

| Key | Status |
|---|---|
| Microsec e-Szignó mobile remote key (mTKSZ, through its key storage provider) | Tried with a test certificate. It asks for approval on the phone for every signature |
| PKCS#12 file (`--pfx`, for tests) | Tried with a test certificate |
| Smart card | Not tried yet |

## Allowed services

There is no confirmation window, so this list is what stops a foreign link from getting a signature. It is **empty
by default**: the program signs for no one until it is set.

Set it at build time:

```
dotnet publish src/SsDirectSignerBridge -c Release -o publish -p:AllowedServices="https://sign.example.com"
```

or with a `bridge.json` next to the exe or in `%LOCALAPPDATA%\ss-direct-signer-bridge`. It replaces the built-in
list, and the installer copies it along with the exe:

```json
{ "allowedServices": ["https://sign.example.com/direct-signer"] }
```

Scheme, host and port must match exactly; the path must be the given one or below it.

## Build and test

```
dotnet test SsDirectSignerBridge.slnx
dotnet publish src/SsDirectSignerBridge -c Release -o publish
```

## Installation

The exe installs itself. Started without arguments, it offers to install for the current user, without
administrator rights: it copies itself to `%LOCALAPPDATA%\Programs\ss-direct-signer-bridge`, registers the
`sign-client://` link and adds an uninstall entry. Silent: `--install`, `--uninstall --quiet`.

The log is `%LOCALAPPDATA%\ss-direct-signer-bridge\bridge.log`. The token is not written to it.

## Language

The web application passes its UI language in the link (`&lang=hu` or `&lang=en`). Without it, the program is
Hungarian on a Hungarian Windows and English elsewhere. The Hungarian text is the resource key; the English texts
are in `src/SsDirectSignerBridge/Resources/Strings.resx`.

## Limitations

- Windows only.
- The exe is not code signed, so SmartScreen may show a warning.
