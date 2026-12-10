using Packman.Helpers;
using System.Windows;
using System.Windows.Controls;

namespace Packman.Views;

public partial class StepReview : UserControl
{
    public StepReview() => InitializeComponent();

    /// <summary>Copies the command line held in the button's Tag.</summary>
    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text } button) ClipboardCopy.Copy(button, text);
    }

    /// <summary>Makes a chosen image the package's icon, the one publishing uploads.</summary>
    private void ChangeIcon_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel { HasPackage: true } vm) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the app icon",
            Filter = "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            vm.CreatePackage.ExtractedIconPath = PsadtLayout.ReplaceIcon(vm.CreatePackage.CurrentPackagePath, dialog.FileName);
            Services.ActivityLog.Shared.Success($"Icon set: {System.IO.Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            Services.ActivityLog.Shared.Error($"The icon was not changed: {ex.Message}");
        }
    }
}
