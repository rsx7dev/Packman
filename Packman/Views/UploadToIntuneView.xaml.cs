using Packman.Helpers;
using Packman.ViewModels;
using System.Windows.Controls;

namespace Packman.Views;

public partial class UploadToIntuneView : UserControl
{
    public UploadToIntuneViewModel ViewModel { get; }

    public UploadToIntuneView()
    {
        ViewModel = new UploadToIntuneViewModel();
        DataContext = ViewModel;
        InitializeComponent();
    }

    /// <summary>Called by the host when the page is shown, to refresh sign-in state.</summary>
    public void Refresh() => ViewModel.Refresh();

    private void Browse_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        var folder = PackageFolderDialog.Show("Select the built PSADT package folder");
        if (folder != null) ViewModel.ProcessSelectedFolder(folder);
    }

    /// <summary>Makes a chosen image the package's icon, the one publishing uploads.</summary>
    private void ChangeIcon_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(ViewModel.PackageRoot)) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the app icon",
            Filter = "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            ViewModel.ChangeIcon(dialog.FileName);
            Services.ActivityLog.Shared.Success($"Icon set: {System.IO.Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            Services.ActivityLog.Shared.Error($"The icon was not changed: {ex.Message}");
        }
    }
}
