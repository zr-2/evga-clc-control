using System.ComponentModel;
using EVGACLCControl.Core.Models;
using EVGACLCControl.ViewModels;
using EVGACLCControl.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace EVGACLCControl;

public sealed partial class MainWindow : Window
{
    public ControllerViewModel ViewModel { get; }

    public MainWindow(ControllerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(WindowTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Cooler.ico"));
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min(area.Width, 1220);
        int height = Math.Min(area.Height, 880);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2, width, height));
        ViewModel.PropertyChanged += OnViewModelChanged;
        Closed += (_, _) => ViewModel.PropertyChanged -= OnViewModelChanged;
        Navigation.SelectedItem = DashboardItem;
    }

    public InfoBarSeverity NoticeSeverity(bool error) => error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;

    private void OnPaneToggleRequested(TitleBar sender, object args) => Navigation.IsPaneOpen = !Navigation.IsPaneOpen;

    private void OnNavigationChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        PageHost.Content = args.IsSettingsSelected ? new SettingsView(ViewModel) : (args.SelectedItem as NavigationViewItem)?.Tag switch
        {
            "dashboard" => new DashboardView(ViewModel),
            "cooling" => new CoolingView(ViewModel),
            "lighting" => new LightingView(ViewModel),
            "profiles" => new ProfilesView(ViewModel),
            _ => PageHost.Content
        };
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ControllerViewModel.AppliedTheme))
        {
            Root.RequestedTheme = ViewModel.AppliedTheme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }
}
