using WoollyDesk.Domain.Folders;
using Xunit;

namespace WoollyDesk.Domain.Tests;

public sealed class FolderIdentityTests
{
    [Fact]
    public void RoundTripsThroughText()
    {
        var identity = FolderIdentity.FromFileIndex(0x1A2B3C4D, 0x00000001_12345678UL);

        Assert.True(FolderIdentity.TryParse(identity.ToString(), out var parsed));
        Assert.Equal(identity, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-identity")]
    [InlineData("zzzzzzzz:0000000000000000")]
    [InlineData("1a2b3c4d:1234")]
    [InlineData(null)]
    public void RejectsMalformedText(string? text)
    {
        Assert.False(FolderIdentity.TryParse(text, out _));
    }

    [Fact]
    public void EmptyIdentity_IsDetected()
    {
        Assert.True(default(FolderIdentity).IsEmpty);
        Assert.False(FolderIdentity.FromFileIndex(1, 2).IsEmpty);
    }
}