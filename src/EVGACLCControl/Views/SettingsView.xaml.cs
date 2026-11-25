using EVGACLCControl.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace EVGACLCControl.Views;

public sealed partial class SettingsView : UserControl
{
    public ControllerViewModel ViewModel { get; }

    public SettingsView(ControllerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public string FirmwareCaption(string version) => $"Firmware: {version}";
}
