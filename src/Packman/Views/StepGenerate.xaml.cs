using Packman.Helpers;
using Packman.ViewModels;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Packman.Views;

public partial class StepGenerate : UserControl
{
    public StepGenerate()
    {
        InitializeComponent();
    }

    private MainViewModel? VM => DataContext as MainViewModel;

    private const string InstallerFilter =
        "Installers and zips (*.msi;*.exe;*.zip)|*.msi;*.exe;*.zip|MSI Files (*.msi)|*.msi|EXE Files (*.exe)|*.exe|Zip archives (*.zip)|*.zip|All Files (*.*)|*.*";

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var create = VM?.CreatePackage;
        if (create == null) return;

        if (create.IsFolderSource)
        {
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Select the source folder" };
            if (folder.ShowDialog() == true) create.LoadSource(folder.FolderName);
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Select the source installer", Filter = InstallerFilter };
        var browsePath = create.SourcesPath;
        if (!string.IsNullOrEmpty(browsePath) && Directory.Exists(Path.GetDirectoryName(browsePath)))
            dialog.InitialDirectory = Path.GetDirectoryName(browsePath);

        if (dialog.ShowDialog() == true)
            create.LoadSource(dialog.FileName);
    }

    // A typed or pasted path is read like a browsed one, once it names a source that exists.
    private void SourcesPath_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) SourcesPath_Commit(sender, e);
    }

    private void SourcesPath_Commit(object sender, RoutedEventArgs e)
    {
        var create = VM?.CreatePackage;
        var path = create?.SourcesPath.Trim().Trim('"');
        if (create == null || string.IsNullOrEmpty(path)) return;
        var readable = Directory.Exists(path)
            || (File.Exists(path) && (ZipSource.IsInstaller(path) || ZipSource.IsZip(path)));
        // Already read: leaving the field again must not wipe the details the user corrected.
        if (!readable || string.Equals(path, create.LoadedSourcePath, StringComparison.OrdinalIgnoreCase)) return;
        create.LoadSource(path);
    }

    private void SourcesPath_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // The first dropped item is the source; anything dropped with it comes along as additional files.
    private void SourcesPath_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return;
        VM?.CreatePackage.LoadSource(paths[0]);
        VM?.CreatePackage.AddExtraSources(paths.Skip(1));
        e.Handled = true;
    }

    private void ExtraSources_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) VM?.CreatePackage.AddExtraSources(paths);
        e.Handled = true;
    }

    private void AddExtraFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Add files to the package", Multiselect = true };
        if (dialog.ShowDialog() == true) VM?.CreatePackage.AddExtraSources(dialog.FileNames);
    }

    private void AddExtraFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Add a folder to the package", Multiselect = true };
        if (dialog.ShowDialog() == true) VM?.CreatePackage.AddExtraSources(dialog.FolderNames);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
        => Services.AppNavigation.Go(Services.AppNavigation.SettingsPaths);

    private void UploadExisting_Click(object sender, RoutedEventArgs e)
        => (Window.GetWindow(this) as MainWindow)?.NavigateToUploadIntune();

    private void BrowseUpgradePackage_Click(object sender, RoutedEventArgs e)
    {
        var folder = PackageFolderDialog.Show("Select existing PSADT package folder");
        if (folder != null) VM?.Upgrade.LoadPackage(folder);
    }

    private void BrowseUpgradeSource_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select New Source File",
            Filter = "Supported Files (*.msi;*.exe)|*.msi;*.exe|MSI Files (*.msi)|*.msi|EXE Files (*.exe)|*.exe|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
            VM?.Upgrade.SetNewSource(dialog.FileName);
    }
}
