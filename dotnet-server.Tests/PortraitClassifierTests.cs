using dotnet_server._Services;
using Xunit;

public class PortraitClassifierTests
{
    [Theory]
    [InlineData("Black and grey portrait", null, true)]
    [InlineData("Dragon sleeve", null, false)]
    [InlineData("surface texture study", null, false)]
    [InlineData(null, "May be an image of one person", true)]
    [InlineData(null, "May be an image of text", false)]
    [InlineData("", "", false)]
    public void ClassifiesPortraitSubjectMatter(string? caption, string? altText, bool expected) =>
        Assert.Equal(expected, PortraitClassifier.IsPortrait(caption, altText));
}
