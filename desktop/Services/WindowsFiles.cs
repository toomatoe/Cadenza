using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace Cadenza.Desktop.Services;

/// <summary>Windows file locations and the Recycle Bin, for adding downloaded songs.</summary>
public static class WindowsFiles
{
    private const string ShellFoldersKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
    private const string DownloadsFolderId = "{374DE290-123F-4565-9164-39C4925E467B}";

    /// <summary>
    /// The user's Downloads folder, wherever they moved it (Explorer keeps that under User Shell Folders),
    /// or <c>%USERPROFILE%\Downloads</c>.
    /// </summary>
    public static string DownloadsFolder()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ShellFoldersKey);
        if (key?.GetValue(DownloadsFolderId) is string { Length: > 0 } path)
            return Environment.ExpandEnvironmentVariables(path);

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// <summary>Moves a file to the Recycle Bin, so removing a download can be undone.</summary>
    public static void RecycleFile(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
}
