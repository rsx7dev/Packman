using Packman.Helpers;
using System.Windows;
using System.Windows.Controls;

namespace Packman.Views.Controls;

/// <summary>Package preview, deployment preview and publish readiness beside the Create wizard.</summary>
public partial class WizardRail : UserControl
{
    public WizardRail() => InitializeComponent();

    /// <summary>Makes a chosen image the package's icon, the one publishing uploads.</summary>
    private void ChangeIcon_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel { HasPackage: true } vm) return;
        IconPicker.Pick(file => vm.CreatePackage.ExtractedIconPath = PsadtLayout.ReplaceIcon(vm.CreatePackage.CurrentPackagePath, file));
    }
}
