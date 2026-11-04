using System.Text.RegularExpressions;

namespace PeakXR.Core;

/// <summary>
/// Hides the account name in home folder paths ("C:\Users\[user]\..."). LogOutput.log is the file players attach to
/// issues, and mod managers keep BepInEx under the user's profile, so every PeakXR log line that prints a path or an
/// IO error goes through <see cref="Redact"/>. Also compiled into the preloader, which cannot reference Core.
/// </summary>
public static class UserPath
{
    // The account name in a home folder path (Linux, macOS, Windows and Wine's Z: view of them).
    private static readonly Regex HomeUser = new(
        @"(?<root>[\\/](?:home|Users|users)[\\/])[^\\/\r\n:;,""'()\[\]]+",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        System.TimeSpan.FromSeconds(1)
    );

    public static string Redact(string text) =>
        string.IsNullOrEmpty(text) ? text : HomeUser.Replace(text, "${root}[user]");
}
