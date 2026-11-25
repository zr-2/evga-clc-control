using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace EVGACLCControl.Controls;

public sealed partial class ColorField : UserControl
{
    private bool editing;

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ColorField), new PropertyMetadata(""));
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Color), typeof(ColorField), new PropertyMetadata(Microsoft.UI.Colors.Black));

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public event Action<string>? EditFailed;
    public event Action<Color>? ColorCommitted;

    public ColorField() => InitializeComponent();

    private async void OnEditColor(object sender, RoutedEventArgs args)
    {
        if (editing || XamlRoot is not { } root)
            return;

        editing = true;
        try
        {
            // Keep the picker independent until confirmation. It updates its own Color while loading
            // and while the spectrum and text inputs normalize the selected color.
            var picker = new ColorPicker
            {
                Color = Color,
                IsAlphaEnabled = false,
                IsColorPreviewVisible = true,
                IsHexInputVisible = true
            };
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = ActualTheme,
                Title = Label,
                Content = picker,
                PrimaryButtonText = "Use color",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary && IsLoaded && Color != picker.Color)
                ColorCommitted?.Invoke(picker.Color);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            Trace.TraceError("Unable to open the color picker: {0}", error);
            EditFailed?.Invoke("The color picker could not open. Close any other dialog and try again.");
        }
        finally { editing = false; }
    }
}
