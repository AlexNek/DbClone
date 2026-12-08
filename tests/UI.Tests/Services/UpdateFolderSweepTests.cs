using System.IO;

namespace UI.Tests.Services;

public sealed class UpdateFolderSweepTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "dbclone-update-sweep-test-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime _cutoff = new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
    private string Folder => Path.Combine(_temp, "DbClone", "updates");

    [Fact]
    public void RemovesOnlyOldTopLevelFilesAndReturnsTheRemovedCount()
    {
        var old = CreateFile(Folder, "old.exe", _cutoff.AddDays(-1));
        var older = CreateFile(Folder, "older.exe", _cutoff.AddDays(-2));
        var recent = CreateFile(Folder, "recent.exe", _cutoff.AddDays(1));
        var atCutoff = CreateFile(Folder, "cutoff.exe", _cutoff);
        var outside = CreateFile(_temp, "outside.exe", _cutoff.AddDays(-1));
        var nested = CreateFile(Path.Combine(Folder, "nested"), "nested.exe", _cutoff.AddDays(-1));

        Assert.Equal(2, UpdateService.SweepUpdateFolder(Folder, _cutoff));
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(older));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(atCutoff));
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(nested));
        Assert.Equal(0, UpdateService.SweepUpdateFolder(Folder, _cutoff));
    }

    [Fact]
    public void AbsentFolderIsANoOpAndIsNotCreated()
    {
        Assert.Equal(0, UpdateService.SweepUpdateFolder(Folder, _cutoff));
        Assert.False(Directory.Exists(_temp));
    }

    [Fact]
    public void LockedOldFileDoesNotBlockOtherDeletionsOrGetCounted()
    {
        var lockedPath = CreateFile(Folder, "locked.exe", _cutoff.AddDays(-1));
        var deletable = CreateFile(Folder, "deletable.exe", _cutoff.AddDays(-1));
        using (File.Open(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(1, UpdateService.SweepUpdateFolder(Folder, _cutoff));
            Assert.True(File.Exists(lockedPath));
            Assert.False(File.Exists(deletable));
        }

        Assert.Equal(1, UpdateService.SweepUpdateFolder(Folder, _cutoff));
        Assert.False(File.Exists(lockedPath));
    }

    private static string CreateFile(string folder, string name, DateTime modifiedUtc)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "fictional installer");
        File.SetLastWriteTimeUtc(path, modifiedUtc);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp))
            Directory.Delete(_temp, recursive: true);
    }
}
