using EVGACLCControl.Core.Models;
using EVGACLCControl.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace EVGACLCControl.Controls;

public sealed partial class CurveEditor : UserControl
{
    private const double Left = 49;
    private const double Top = 12;
    private const double Bottom = 32;
    private const double Right = 24;
    private CoolingEditor? editor;
    private int? activePoint;
    private uint? pointerId;

    public CurveEditor()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (editor is null)
                return;
            editor.CurveChanged += Redraw;
            Redraw();
        };
        Unloaded += (_, _) =>
        {
            if (editor is not null)
                editor.CurveChanged -= Redraw;
        };
        ActualThemeChanged += (_, _) => Redraw();
    }

    public void SetEditor(CoolingEditor value) => editor = value;

    private double PlotWidth => Math.Max(1, Plot.ActualWidth - Left - Right);
    private double PlotHeight => Math.Max(1, Plot.ActualHeight - Top - Bottom);
    private double X(double value) => Left + (value - 20) * PlotWidth / 40;
    private double Y(double value) => Top + (100 - value) * PlotHeight / 100;

    private void OnSizeChanged(object sender, SizeChangedEventArgs args) => Redraw();

    private void Redraw()
    {
        if (editor is null || PlotWidth <= 1 || PlotHeight <= 1)
            return;
        Plot.Children.Clear();
        bool dark = ActualTheme == ElementTheme.Dark;
        var grid = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 66, 75, 84) : ColorHelper.FromArgb(255, 220, 225, 231));
        var text = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 203, 214, 223) : ColorHelper.FromArgb(255, 69, 78, 89));
        var accent = Foreground;
        var surface = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 34, 42, 50) : Colors.White);
        void Put(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            Plot.Children.Add(element);
        }
        void GridLine(double x1, double y1, double x2, double y2) =>
            Plot.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = grid, StrokeThickness = 1 });
        TextBlock Label(string value) => new() { Text = value, FontSize = 11, Foreground = text };

        for (int temperature = 20; temperature <= 60; temperature += 10)
        {
            GridLine(X(temperature), Y(100), X(temperature), Y(0));
            Put(Label(editor.TemperatureUnit.Format(temperature)), X(temperature) - 15, Y(0) + 9);
        }
        for (int duty = 0; duty <= 100; duty += 25)
        {
            GridLine(X(20), Y(duty), X(60), Y(duty));
            Put(Label($"{duty}%"), 4, Y(duty) - 8);
        }

        var line = new Polyline { Stroke = accent, StrokeThickness = 2.5 };
        var area = new Polygon { Fill = accent, Opacity = 0.11 };
        area.Points.Add(new(X(editor.Points[0].ToPoint().Temperature), Y(0)));
        foreach (var point in editor.Points)
        {
            Point position = new(X(point.ToPoint().Temperature), Y(point.Duty));
            line.Points.Add(position);
            area.Points.Add(position);
        }
        area.Points.Add(new(X(60), Y(0)));
        Plot.Children.Add(area);
        Plot.Children.Add(line);
        foreach (var point in editor.Points)
        {
            double diameter = point.Index == activePoint ? 15 : 11;
            Put(new Ellipse
            {
                Width = diameter, Height = diameter, Fill = point.Editable ? accent : surface,
                Stroke = accent, StrokeThickness = 2
            }, X(point.ToPoint().Temperature) - diameter / 2, Y(point.Duty) - diameter / 2);
        }
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (editor is null || pointerId is not null)
            return;
        var pointer = args.GetCurrentPoint(Plot);
        if (!pointer.Properties.IsLeftButtonPressed)
            return;
        Point position = pointer.Position;
        var nearest = editor.Points.Where(point => point.Editable)
            .Select(point => (Point: point, Distance: Math.Pow(X(point.ToPoint().Temperature) - position.X, 2)
                + Math.Pow(Y(point.Duty) - position.Y, 2)))
            .OrderBy(result => result.Distance).FirstOrDefault();
        if (nearest.Point is null || nearest.Distance > 18 * 18 || !Plot.CapturePointer(args.Pointer))
            return;
        activePoint = nearest.Point.Index;
        pointerId = args.Pointer.PointerId;
        args.Handled = true;
        Redraw();
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs args)
    {
        if (activePoint is not { } index || pointerId != args.Pointer.PointerId)
            return;
        Point position = args.GetCurrentPoint(Plot).Position;
        int temperature = (int)Math.Round(20 + (position.X - Left) * 40 / PlotWidth);
        int duty = (int)Math.Round(100 - (position.Y - Top) * 100 / PlotHeight);
        editor!.MovePoint(index, temperature, duty);
        args.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs args)
    {
        if (pointerId == args.Pointer.PointerId)
        {
            Plot.ReleasePointerCapture(args.Pointer);
            OnCaptureLost(sender, args);
            args.Handled = true;
        }
    }

    private void OnCaptureLost(object sender, PointerRoutedEventArgs args)
    {
        if (pointerId != args.Pointer.PointerId)
            return;
        pointerId = null;
        activePoint = null;
        Redraw();
    }
}
