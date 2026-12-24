namespace SsDirectSignerBridge;

/// <summary>A small log for support (%LOCALAPPDATA%\ss-direct-signer-bridge\bridge.log); never the token.</summary>
internal static class Log
{
    private const long MaxSize = 1024 * 1024;
    private static readonly Lock Gate = new();

    /// <summary>Off in the tests, so they do not write into the user's log.</summary>
    public static bool Enabled { get; set; } = true;

    public static void Write(string message)
    {
        if (!Enabled)
        {
            return;
        }
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.DataDirectory);
                string file = Path.Combine(Paths.DataDirectory, "bridge.log");
                if (File.Exists(file) && new FileInfo(file).Length > MaxSize)
                {
                    File.Move(file, file + ".1", overwrite: true);
                }
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
            // logging must not stop a signature
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
