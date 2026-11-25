using EVGACLCControl.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace EVGACLCControl.Views;

public sealed partial class CoolingView : UserControl
{
    public ControllerViewModel ViewModel { get; }

    public CoolingView(ControllerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Graph.SetEditor(viewModel.Cooling);
    }
}
