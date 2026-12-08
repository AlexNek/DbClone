namespace UI.Tests.Services;

public sealed class InstalledVersionReaderTests
{
    [Theory]
    [InlineData("1.5.0+Branch.master.Sha.fictional", "1.5.0", "1.5.0")]
    [InlineData("1.2.3", "9.9.9", "1.2.3")]
    [InlineData("1.5+first+second", "9.9.9", "1.5")]
    public void InformationalVersionBeforeFirstPlusTakesPrecedence(string informational, string fallback, string expected)
    {
        Assert.Equal(Version.Parse(expected), UpdateService.InstalledVersionFrom(informational, fallback));
    }

    [Theory]
    [InlineData("not-a-version+metadata")]
    [InlineData("1.5.0-preview+metadata")]
    [InlineData("")]
    [InlineData(null)]
    public void InvalidInformationalVersionUsesGitVersion(string? informational)
    {
        Assert.Equal(new Version(2, 3, 4), UpdateService.InstalledVersionFrom(informational, "2.3.4"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("invalid", "invalid")]
    [InlineData("+metadata", "1.5.0+metadata")]
    public void UnparseableSourcesReturnNullForTheCallersAssemblyFallback(string? informational, string? fallback)
    {
        Assert.Null(UpdateService.InstalledVersionFrom(informational, fallback));
    }
}
