using System.IO;

namespace UI.Tests.Services;

public sealed class UpdateInstallerTargetTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "dbclone-update-target-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void CallsShareTheUpdatesFolderButHaveUniqueNamesWithoutCreatingFiles()
    {
        var first = UpdateInstallerTarget.Create(_temp, "1.5.0");
        var second = UpdateInstallerTarget.Create(_temp, "1.5.0");

        Assert.Equal(Path.Combine(_temp, "DbClone", "updates"), first.Folder);
        Assert.Equal(first.Folder, second.Folder);
        Assert.Equal(first.Folder, Path.GetDirectoryName(first.FilePath));
        Assert.NotEqual(first.FilePath, second.FilePath);
        Assert.Matches(@"^DbClone-Setup-1\.5\.0-[0-9a-f]{32}\.exe$", Path.GetFileName(first.FilePath));
        Assert.False(Directory.Exists(_temp));
    }

    [Fact]
    public void LockedFirstPathDoesNotPreventWritingTheSecondTarget()
    {
        var first = UpdateInstallerTarget.Create(_temp, "1.5");
        Directory.CreateDirectory(first.Folder);
        using var locked = File.Open(first.FilePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<IOException>(() => File.Open(first.FilePath, FileMode.Open, FileAccess.Write, FileShare.None));

        var second = UpdateInstallerTarget.Create(_temp, "1.5");
        using var writable = File.Open(second.FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        writable.WriteByte(42);

        Assert.Equal(1, writable.Length);
        Assert.NotEqual(first.FilePath, second.FilePath);
        Assert.Equal(first.Folder, second.Folder);
    }

    [Theory]
    [InlineData("../../1:5\\bad?*|<>\"\0", ".._.._1_5_bad_______")]
    [InlineData("1.5.0+metadata", "1.5.0_metadata")]
    [InlineData(null, "unknown")]
    [InlineData("", "unknown")]
    [InlineData("  ", "unknown")]
    public void VersionIsSanitizedInsideTheFileName(string? version, string expected)
    {
        var target = UpdateInstallerTarget.Create(_temp, version);

        Assert.Equal(Path.Combine(_temp, "DbClone", "updates"), Path.GetDirectoryName(target.FilePath));
        Assert.StartsWith("DbClone-Setup-" + expected + "-", Path.GetFileName(target.FilePath));
        Assert.DoesNotContain(Path.GetFileName(target.FilePath), c => Path.GetInvalidFileNameChars().Contains(c));
        Assert.False(Directory.Exists(_temp));
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp))
            Directory.Delete(_temp, recursive: true);
    }
}
