using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace DbClone.UI.Services;

internal static class UpdateFailureDescription
{
    internal static string Describe(Exception exception, string? targetFolder, EUpdatePhase phase)
    {
        var code = WindowsErrorCode(exception);
        return code switch
        {
            32 or 33 => "The installer file is still in use by a previous attempt. Try again.",
            112 or 39 => "There is not enough disk space to save the installer. Free some space and try again.",
            5 when phase == EUpdatePhase.LaunchingInstaller =>
                "Permission denied when starting the installer. Check that it is allowed to run on this computer and try again.",
            5 => $"Permission denied for the update folder '{targetFolder ?? "unknown"}'. Check folder permissions and try again.",
            1223 => "Installation was cancelled in the User Account Control prompt.",
            225 or 226 => "Windows reported that antivirus software blocked the installer.",
            _ => exception switch
            {
                HttpRequestException => "Download failed. Check your internet connection and try again.",
                CryptographicException => exception.Message,
                IOException => "Could not save the installer file. Check disk space and try again.",
                Win32Exception win32 => $"Could not launch the installer (Windows error {win32.NativeErrorCode}): {win32.Message}",
                _ => $"Update failed: {exception.Message}"
            }
        };
    }

    private static int? WindowsErrorCode(Exception exception)
    {
        if (exception is Win32Exception win32)
            return win32.NativeErrorCode;

        if (exception is IOException or UnauthorizedAccessException &&
            ((uint)exception.HResult & 0xffff0000u) == 0x80070000u)
            return exception.HResult & 0xffff;

        return null;
    }
}
