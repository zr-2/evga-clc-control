using System.Collections.Specialized;
using System.ComponentModel;
using EVGACLCControl.Core.Models;
using EVGACLCControl.ViewModels;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EVGACLCControl.Views;

public sealed partial class DashboardView : UserControl
{
    private CanvasControl? chart;
    public ControllerViewModel ViewModel { get; }

    public DashboardView(ControllerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += (_, _) => chart?.Invalidate();
    }

    public Visibility ShowConnectionDetail(string detail) =>
        string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        chart = new CanvasControl { Height = 360 };
        chart.Draw += DrawChart;
        ChartHost.Content = chart;
        ViewModel.History.CollectionChanged += OnHistoryChanged;
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        ViewModel.History.CollectionChanged -= OnHistoryChanged;
        ViewModel.PropertyChanged -= OnViewModelChanged;
        if (chart is null)
            return;
        chart.Draw -= DrawChart;
        chart.RemoveFromVisualTree();
        ChartHost.Content = null;
        chart = null;
    }

    private void OnHistoryChanged(object? sender, NotifyCollectionChangedEventArgs args) => chart?.Invalidate();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ControllerViewModel.AppliedTemperatureUnit))
            chart?.Invalidate();
    }

    private void OnRangeChanged(object sender, SelectionChangedEventArgs args) => chart?.Invalidate();

    private void OnKpiGridSizeChanged(object sender, SizeChangedEventArgs args)
    {
        int columns = args.NewSize.Width switch { >= 600 => 4, >= 290 => 2, _ => 1 };
        if (KpiGrid.ColumnDefinitions.Count == columns)
            return;
        KpiGrid.ColumnDefinitions.Clear();
        for (int index = 0; index < columns; index++)
            KpiGrid.ColumnDefinitions.Add(new ColumnDefinition());
        FrameworkElement[] cards = [TemperatureCard, FanCard, PumpCard, ProfileCard];
        KpiGrid.RowDefinitions.Clear();
        for (int index = 0; index * columns < cards.Length; index++)
            KpiGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int index = 0; index < cards.Length; index++)
        {
            Grid.SetRow(cards[index], index / columns);
            Grid.SetColumn(cards[index], index % columns);
        }
    }

    private void DrawChart(CanvasControl sender, CanvasDrawEventArgs args)
    {
        float width = (float)sender.ActualWidth;
        if (width < 125)
            return;

        var drawing = args.DrawingSession;
        bool dark = ActualTheme == ElementTheme.Dark;
        var foreground = dark ? ColorHelper.FromArgb(255, 217, 225, 231) : ColorHelper.FromArgb(255, 45, 52, 62);
        var grid = dark ? ColorHelper.FromArgb(255, 65, 77, 89) : ColorHelper.FromArgb(255, 218, 225, 232);
        var accent = (Foreground as SolidColorBrush)?.Color ?? (dark ? Colors.LightSeaGreen : Colors.Teal);
        var fan = dark ? ColorHelper.FromArgb(255, 120, 181, 255) : ColorHelper.FromArgb(255, 46, 99, 179);
        var pump = dark ? ColorHelper.FromArgb(255, 204, 170, 246) : ColorHelper.FromArgb(255, 122, 73, 162);
        using var small = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 11 };
        using var label = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 13 };
        const float left = 49;
        float right = width - 21;
        float span = right - left;
        int seconds = Range.SelectedIndex == 0 ? 60 : 120;
        var end = DateTimeOffset.Now;
        var start = end.AddSeconds(-seconds);
        var samples = ViewModel.History.Where(sample => sample.Timestamp >= start && sample.Timestamp <= end).ToArray();
        float X(DateTimeOffset time) => left + span * (float)((time - start).TotalSeconds / seconds);
        float AxisX(int step) => left + step * span / 4;

        var unit = ViewModel.AppliedTemperatureUnit;
        DrawLane(0, $"Liquid temperature ({unit.Symbol()})", 20,
            Math.Max(60, MathF.Ceiling(samples.Select(sample => (float)sample.Temperature).DefaultIfEmpty(60).Max() / 10) * 10),
            sample => sample.Temperature, accent, amount => unit.ToDisplay(amount).ToString("0.#"));
        DrawLane(1, "Fan speed (RPM)", 0,
            Math.Max(3000, MathF.Ceiling(samples.Select(sample => (float)sample.FanRpm).DefaultIfEmpty(0).Max() / 500) * 500),
            sample => sample.FanRpm, fan);
        DrawLane(2, "Pump speed (RPM)", 0,
            Math.Max(4000, MathF.Ceiling(samples.Select(sample => (float)sample.PumpRpm).DefaultIfEmpty(0).Max() / 500) * 500),
            sample => sample.PumpRpm, pump);

        for (int step = 0; step <= 4; step++)
        {
            string text = step == 4 ? "Now" : $"{seconds - step * seconds / 4}s";
            drawing.DrawText(text, AxisX(step) - (step == 0 ? 0 : 13), 336, foreground, small);
        }

        void DrawLane(int lane, string name, float minimum, float maximum,
            Func<CoolerTelemetry, double> value, Windows.UI.Color color, Func<float, string>? formatAxis = null)
        {
            float top = 21 + lane * 110;
            const float height = 84;
            float Y(double amount) => top + height * (1 - (float)Math.Clamp((amount - minimum) / (maximum - minimum), 0, 1));
            drawing.DrawText(name, left, top - 19, color, label);
            for (int step = 0; step <= 4; step++)
            {
                float x = AxisX(step);
                drawing.DrawLine(x, top, x, top + height, grid);
            }
            for (int step = 0; step < 3; step++)
            {
                float amount = minimum + step * (maximum - minimum) / 2;
                float y = Y(amount);
                drawing.DrawLine(left, y, right, y, grid);
                drawing.DrawText(formatAxis?.Invoke(amount) ?? $"{amount:0}", 3, y - 7, foreground, small);
            }
            if (samples.Length == 0)
                return;
            for (int index = 1; index < samples.Length; index++)
            {
                var previous = samples[index - 1];
                var current = samples[index];
                if ((current.Timestamp - previous.Timestamp).TotalSeconds <= 2.5)
                    drawing.DrawLine(X(previous.Timestamp), Y(value(previous)), X(current.Timestamp), Y(value(current)), color, 2);
            }
            var last = samples[^1];
            drawing.FillCircle(X(last.Timestamp), Y(value(last)), 3, color);
        }
    }
}
