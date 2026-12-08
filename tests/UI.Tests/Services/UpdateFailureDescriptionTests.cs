using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace UI.Tests.Services;

public sealed class UpdateFailureDescriptionTests
{
    private static readonly string Folder = Path.Combine("fictional-temp", "DbClone", "updates");

    [Fact]
    public void SharingViolationsNameThePreviousAttemptNotAntivirus()
    {
        foreach (var exception in WindowsErrors(32, 33))
        {
            var message = Describe(exception);
            Assert.Contains("still in use by a previous attempt", message);
            AssertNoAntivirus(message);
        }
    }

    [Fact]
    public void DiskFullNamesDiskSpaceNotAntivirus()
    {
        foreach (var exception in WindowsErrors(112, 39))
        {
            var message = Describe(exception);
            Assert.Contains("disk space", message);
            AssertNoAntivirus(message);
        }
    }

    [Fact]
    public void SaveAccessDenialNamesExplicitFolderAndPermissionNotAntivirus()
    {
        foreach (var exception in WindowsErrors(5).Append(new UnauthorizedAccessException("zugriff refusé")))
        {
            var message = Describe(exception);
            Assert.Contains(Folder, message);
            Assert.Contains("permission", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("zugriff refusé", message);
            AssertNoAntivirus(message);
        }
    }

    [Fact]
    public void LaunchAccessDenialNamesTheLaunchNotTheUpdateFolder()
    {
        foreach (var exception in WindowsErrors(5).Append(new UnauthorizedAccessException("zugriff refusé")))
        {
            var message = Describe(exception, EUpdatePhase.LaunchingInstaller);
            Assert.Contains("starting the installer", message);
            Assert.DoesNotContain(Folder, message);
            AssertNoAntivirus(message);
        }
    }

    [Fact]
    public void UacCancellationNamesThePrompt()
    {
        var message = Describe(new Win32Exception(1223, "fictional native message"));
        Assert.Contains("cancelled in the User Account Control prompt", message);
        AssertNoAntivirus(message);
    }

    [Fact]
    public void OtherWin32ErrorsKeepTheirRealCodeAndMeaningfulMessage()
    {
        var message = Describe(new Win32Exception(193, "fictional invalid executable"));
        Assert.Contains("Windows error 193", message);
        Assert.Contains("fictional invalid executable", message);
        AssertNoAntivirus(message);
    }

    [Fact]
    public void OnlyExplicitWindowsAntivirusCodesAreClassifiedAsAntivirus()
    {
        foreach (var exception in WindowsErrors(225, 226))
            Assert.Contains("antivirus", Describe(exception));
    }

    [Fact]
    public void NetworkFailureKeepsTheExistingSentence()
    {
        Assert.Equal("Download failed. Check your internet connection and try again.",
            Describe(new HttpRequestException("fictional network failure")));
    }

    [Fact]
    public void CryptographicFailureKeepsItsOwnSentence()
    {
        const string reason = "The downloaded installer checksum does not match the release metadata.";
        Assert.Equal(reason, Describe(new CryptographicException(reason)));
    }

    [Fact]
    public void OtherIoErrorsKeepTheExistingSentenceRegardlessOfLocalizedAccessText()
    {
        foreach (var exception in new[]
        {
            new IOException("The process cannot access a fictional file"),
            new IOException("zugriff refusé"),
            new IOException("fictional device error", unchecked((int)0x8007045d))
        })
        {
            var message = Describe(exception);
            Assert.Equal("Could not save the installer file. Check disk space and try again.", message);
            AssertNoAntivirus(message);
        }
    }

    [Fact]
    public void MatchingLowBitsWithoutWindowsHresultFacilityDoNotInventACondition()
    {
        foreach (var code in new[] { 32, 33, 112, 39, 5, 1223, 225, 226 })
        {
            var message = Describe(new IOException("fictional error", unchecked((int)0x80130000) | code));
            Assert.Equal("Could not save the installer file. Check disk space and try again.", message);
            AssertNoAntivirus(message);
        }
    }

    [Fact]
    public void FallbackKeepsTheOriginalMeaningfulMessage()
    {
        Assert.Equal("Update failed: fictional unexpected failure",
            Describe(new InvalidOperationException("fictional unexpected failure")));
    }

    private static IEnumerable<Exception> WindowsErrors(params int[] codes)
    {
        foreach (var code in codes)
        {
            yield return new IOException("zugriff refusé", unchecked((int)0x80070000) | code);
            yield return new Win32Exception(code, "zugriff refusé");
        }
    }

    private static string Describe(Exception exception, EUpdatePhase phase = EUpdatePhase.SavingInstaller) =>
        UpdateFailureDescription.Describe(exception, Folder, phase);

    private static void AssertNoAntivirus(string message) =>
        Assert.DoesNotContain("antivirus", message, StringComparison.OrdinalIgnoreCase);
}
