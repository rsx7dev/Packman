using System.Windows;
using System.Windows.Controls;
using Packman.Services;

namespace Packman.Views;

public partial class StepUpload : UserControl
{
    public StepUpload()
    {
        InitializeComponent();
    }

    private void OpenIntuneDefaults_Click(object sender, RoutedEventArgs e)
        => AppNavigation.Go(AppNavigation.SettingsDefaults);

    private void BrowseScript_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel main) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the detection script",
            Filter = "PowerShell scripts (*.ps1)|*.ps1",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) main.Upload.ScriptPath = dialog.FileName;
    }
}
