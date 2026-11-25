using System.Diagnostics;
using System.Runtime.InteropServices;
using EVGACLCControl.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EVGACLCControl.Views;

public sealed partial class ProfilesView : UserControl
{
    private bool confirmingDeletion;

    public ControllerViewModel ViewModel { get; }

    public ProfilesView(ControllerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public string ActiveProfileCaption(string name) => $"Active profile: {name}";

    private async void OnDelete(object sender, RoutedEventArgs args)
    {
        if (confirmingDeletion || XamlRoot is not { } root || ViewModel.SelectedProfile is not { } profile)
            return;

        confirmingDeletion = true;
        try
        {
            var confirmation = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = ActualTheme,
                Title = "Delete profile?",
                Content = $"Delete ‘{profile.Name}’ from the saved profiles?",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };
            if (await confirmation.ShowAsync() == ContentDialogResult.Primary)
                await ViewModel.DeleteSelectedProfileAsync(profile.Id);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            Trace.TraceError("Unable to confirm profile deletion: {0}", error);
            ViewModel.Report("The confirmation could not open. Close any other dialog and try again.", error: true);
        }
        finally { confirmingDeletion = false; }
    }
}
