using System.Windows;
using System.Windows.Controls;
using Packman.Helpers;
using Packman.ViewModels;

namespace Packman.Views.Controls;

/// <summary>Test session panel: package, target, how it runs, and the run actions.</summary>
public partial class RemoteTestRail : UserControl
{
    public RemoteTestRail() => InitializeComponent();

    /// <summary>Picks a package built earlier on the share.</summary>
    private void BrowsePackage_Click(object sender, RoutedEventArgs e)
    {
        var folder = PackageFolderDialog.Show("Select the PSADT package folder to test");
        if (folder != null) (DataContext as RemoteTestViewModel)?.SelectPackage(folder);
    }
}
