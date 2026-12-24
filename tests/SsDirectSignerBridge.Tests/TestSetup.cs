using System.Runtime.CompilerServices;

namespace SsDirectSignerBridge.Tests;

internal static class TestSetup
{
    [ModuleInitializer]
    internal static void NoLog() => Log.Enabled = false;
}
