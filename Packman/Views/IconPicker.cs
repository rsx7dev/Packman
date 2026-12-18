using Packman.Services;
using System.IO;

namespace Packman.Views;

/// <summary>The "Choose the app icon" dialog behind both Change icon buttons.</summary>
internal static class IconPicker
{
    /// <summary>Lets the user pick a PNG or JPEG, hands it to <paramref name="apply"/> and logs how that went.</summary>
    public static void Pick(Action<string> apply)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the app icon",
            Filter = "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            apply(dialog.FileName);
            ActivityLog.Shared.Success($"Icon set: {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ActivityLog.Shared.Error($"The icon was not changed: {ex.Message}");
        }
    }
}
