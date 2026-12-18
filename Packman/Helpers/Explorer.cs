using Packman.Services;
using System.Diagnostics;

namespace Packman.Helpers;

/// <summary>Opens folders in File Explorer.</summary>
public static class Explorer
{
    public static void Open(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    /// <summary>Opens the folder, or tells the user why it could not be opened. Does nothing without a path.</summary>
    public static void OpenOrWarn(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return;
        try
        {
            Open(folder);
        }
        catch (Exception ex)
        {
            AppServices.Dialogs.Warn($"Could not open folder: {ex.Message}", "Error");
        }
    }
}
