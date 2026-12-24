using System.Globalization;
using System.Resources;

namespace SsDirectSignerBridge;

/// <summary>UI text: the Hungarian text is the key, Resources/Strings.resx holds the English text.</summary>
internal static class Loc
{
    private static readonly ResourceManager EnglishText = new("SsDirectSignerBridge.Resources.Strings", typeof(Loc).Assembly);

    /// <summary>Hungarian until <see cref="Choose"/> runs, so tests see the source text.</summary>
    public static bool IsEnglish { get; private set; }

    public static void Choose(string? linkLanguage) => IsEnglish = WantsEnglish(linkLanguage, CultureInfo.CurrentUICulture);

    /// <summary>The link's lang parameter wins, then the Windows display language. Anything but Hungarian is English.</summary>
    internal static bool WantsEnglish(string? linkLanguage, CultureInfo uiCulture)
    {
        string language = string.IsNullOrWhiteSpace(linkLanguage) ? uiCulture.TwoLetterISOLanguageName : linkLanguage.Trim();
        return !language.StartsWith("hu", StringComparison.OrdinalIgnoreCase);
    }

    public static string T(string hungarian, params object?[] args) => Format(hungarian, IsEnglish, args);

    internal static string Format(string hungarian, bool english, params object?[] args)
    {
        string text = english ? EnglishText.GetString(hungarian, CultureInfo.InvariantCulture) ?? hungarian : hungarian;
        return args.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, args);
    }
}
