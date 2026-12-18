using System.Windows.Controls;

namespace Packman.Views.Controls;

/// <summary>Read-only assignment list (intent badge + group); bind DataContext to the app's AssignedGroup list.</summary>
public partial class AssignmentGlance : UserControl
{
    public AssignmentGlance() => InitializeComponent();
}
