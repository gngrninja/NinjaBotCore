using NinjaBotHelpers.WarcraftLogs.Auth;
using Xunit;

namespace NinjaBotHelpers.Tests.WarcraftLogs;

// What a Warcraft Logs site said when it refused a request, as it goes into a log line.
public class WclRefusalReasonTests
{
    private const string OptIn = "To use the WoW Forever API, the API key must be opted into the new API rate limits. See https://forever.warcraftlogs.com/profile for opt-in.";

    [Fact]
    public void TheForeverSitesOptInRefusalIsReadWhole()
        => Assert.Equal(OptIn, WclResponseBody.RefusalReason($@"{{""status"":401,""error"":""{OptIn}""}}"));

    [Fact]
    public void AMessageIsReadWhenThereIsNoError()
        => Assert.Equal("Unauthenticated.", WclResponseBody.RefusalReason(@"{""message"":""Unauthenticated.""}"));

    [Fact]
    public void AnEmptyErrorFallsBackToTheMessage()
        => Assert.Equal("Too Many Attempts.", WclResponseBody.RefusalReason(@"{""error"":""  "",""message"":""Too Many Attempts.""}"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no")]
    [InlineData("<html><title>Just a moment...</title></html>")]
    [InlineData(@"{""message"": """"}")]
    [InlineData(@"{""status"":401}")]
    [InlineData(@"{""error"":{""code"":7},""message"":null}")]
    [InlineData(@"[""error"",""message""]")]
    [InlineData(@"""error""")]
    [InlineData("{\"error\":\"unterminated")]
    public void ABodyWithNothingToSayGivesNoReason(string? body)
        => Assert.Null(WclResponseBody.RefusalReason(body));

    [Fact]
    public void AReasonIsKeptToOneLine()
        => Assert.Equal("first second third", WclResponseBody.RefusalReason("{\"error\":\"first\\r\\n second\\t\\u0007third \"}"));

    [Fact]
    public void ALongReasonIsCutShort()
    {
        var reason = WclResponseBody.RefusalReason($@"{{""error"":""{new string('x', 5000)}""}}");

        Assert.Equal(new string('x', WclResponseBody.MaxRefusalReason) + "…", reason);
    }

    [Fact]
    public void AReasonAtTheLimitIsLeftWhole()
    {
        var text = new string('y', WclResponseBody.MaxRefusalReason);

        Assert.Equal(text, WclResponseBody.RefusalReason($@"{{""error"":""{text}""}}"));
    }

    [Fact]
    public void TheMessageCarriesTheStatusAndTheReasonWhenThereIsOne()
    {
        Assert.Equal("WCL GraphQL failed with HTTP 401: nope", WclResponseBody.RefusalMessage("WCL GraphQL", 401, "nope"));
        Assert.Equal("WCL GraphQL failed with HTTP 503.", WclResponseBody.RefusalMessage("WCL GraphQL", 503, null));
    }
}
