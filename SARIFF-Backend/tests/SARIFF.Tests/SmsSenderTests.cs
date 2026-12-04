using SARIFF.Infrastructure.Services;
using Xunit;

namespace SARIFF.Tests;

/// <summary>An unapproved sender ID makes Africa's Talking refuse every SMS, so none is invented.</summary>
public class SmsSenderTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("none", null)]
    [InlineData("NONE", null)]
    [InlineData("SARIFF", "SARIFF")]
    [InlineData(" MyBureau ", "MyBureau")]
    public void Only_a_configured_sender_is_used(string? configured, string? expected) =>
        Assert.Equal(expected, SmsService.SenderFor(configured));
}
