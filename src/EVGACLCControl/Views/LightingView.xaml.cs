using EVGACLCControl.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace EVGACLCControl.Views;

public sealed partial class LightingView : UserControl
{
    public ControllerViewModel ViewModel { get; }

    public LightingView(ControllerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        PrimaryField.ColorCommitted += color => ViewModel.Lighting.Primary = color;
        SecondaryField.ColorCommitted += color => ViewModel.Lighting.Secondary = color;
        CoolField.ColorCommitted += color => ViewModel.Lighting.Cool = color;
        WarmField.ColorCommitted += color => ViewModel.Lighting.Warm = color;
        CriticalField.ColorCommitted += color => ViewModel.Lighting.Critical = color;
        foreach (var field in new[] { PrimaryField, SecondaryField, CoolField, WarmField, CriticalField })
            field.EditFailed += message => ViewModel.Report(message, error: true);
    }
}
