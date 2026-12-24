using System.Globalization;

namespace SsDirectSignerBridge.Tests;

public class LocTests
{
    [Theory]
    [InlineData("en", "hu-HU", true)]
    [InlineData("hu", "en-US", false)]
    [InlineData(null, "hu-HU", false)]
    [InlineData(null, "de-DE", true)]
    [InlineData("", "en-US", true)]
    public void LinkLanguageWinsOverWindows(string? link, string windows, bool english) =>
        Assert.Equal(english, Loc.WantsEnglish(link, CultureInfo.GetCultureInfo(windows)));

    [Fact]
    public void TranslatesAndFormats()
    {
        Assert.Equal("Service: sign-host", Loc.Format("Szolgáltatás: {0}", true, "sign-host"));
        Assert.Equal("Szolgáltatás: sign-host", Loc.Format("Szolgáltatás: {0}", false, "sign-host"));
        Assert.Equal("Nincs ilyen szöveg", Loc.Format("Nincs ilyen szöveg", true));
    }

    [Fact]
    public void ReadsTheLanguageFromTheLink()
    {
        Assert.Equal("en", BridgeLink.LanguageOf("sign-client://sign?service=https%3A%2F%2Fsign-host&amp;token=t&amp;lang=en"));
        Assert.Null(BridgeLink.LanguageOf("sign-client://sign?service=https%3A%2F%2Fsign-host&token=t"));
        Assert.Null(BridgeLink.LanguageOf("not a link"));
        Assert.Equal("t", BridgeLink.Parse("sign-client://sign?service=https%3A%2F%2Fsign-host&token=t&lang=en").Token);
    }
}
