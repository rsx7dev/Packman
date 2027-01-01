using Packman.Services;
using Packman.ViewModels;
using System.Windows.Controls;

namespace Packman.Views;

public partial class CatalogView : UserControl
{
    public CatalogViewModel ViewModel { get; } = new();

    public CatalogView()
    {
        DataContext = ViewModel;
        InitializeComponent();
    }

    /// <summary>Loads the list the first time the screen is shown.</summary>
    public void Load() => ErrorReporter.FireAndForget(() => ViewModel.LoadAsync());
}
