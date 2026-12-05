using Xunit;

namespace DLsiteMetadata.Tests;

public class DLsiteMetadataProviderTests
{
    [Theory]
    [InlineData("RJ123456", "RJ123456")]
    [InlineData("RJ01234567", "RJ01234567")]
    [InlineData("Game Name (RJ123456)", "RJ123456")]
    [InlineData("(RJ123456) Game Name", "RJ123456")]
    [InlineData("Game Name [RJ01234567] v1.0", "RJ01234567")]
    [InlineData("rj123456 - Game Name", "RJ123456")]
    [InlineData("RE123456", "RE123456")]
    [InlineData("BJ01234567", "BJ01234567")]
    [InlineData("VJ123456", "VJ123456")]
    public void TryExtractWorkId_extracts_id_from_anywhere_in_name(string input, string expectedId)
    {
        var ok = DLsiteMetadataProvider.TryExtractWorkId(input, out var workId);

        Assert.True(ok);
        Assert.Equal(expectedId, workId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Normal Game Title")]
    [InlineData("Game Name (RJ12345)")]
    [InlineData("Game Name (RJ1234567)")]
    [InlineData("Game Name (RJ123456789)")]
    public void TryExtractWorkId_returns_false_when_no_valid_id_is_present(string input)
    {
        var ok = DLsiteMetadataProvider.TryExtractWorkId(input, out var workId);

        Assert.False(ok);
        Assert.Null(workId);
    }

    [Theory]
    [InlineData(null, "Game Name (RJ123456)", "https://www.dlsite.com/home/work/=/product_id/RJ123456.html")]
    [InlineData(null, "(RJ01234567) Game Name", "https://www.dlsite.com/home/work/=/product_id/RJ01234567.html")]
    [InlineData("https://www.dlsite.com/maniax/work/=/product_id/RJ999999.html", "Game Name (RJ123456)", "https://www.dlsite.com/maniax/work/=/product_id/RJ999999.html")]
    [InlineData(null, "https://www.dlsite.com/maniax/work/=/product_id/RJ999999.html", "https://www.dlsite.com/maniax/work/=/product_id/RJ999999.html")]
    [InlineData(null, "Normal Game Title", null)]
    public void ResolveProductUrl_prefers_valid_link_then_url_then_extracted_id(
        string dlsiteLink,
        string gameName,
        string expectedUrl)
    {
        var resolved = DLsiteMetadataProvider.ResolveProductUrl(dlsiteLink, gameName);

        Assert.Equal(expectedUrl, resolved);
    }
}
