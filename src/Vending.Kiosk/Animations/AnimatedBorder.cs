using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Vending.Kiosk.Animations;

/// <summary>
/// Port of the old AnimatedBorderHelper as an attached property usable from XAML:
/// <c>anim:AnimatedBorder.IsEnabled="True"</c> gives a border whose highlight keeps running around it.
/// </summary>
public static class AnimatedBorder
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(AnimatedBorder), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IsEnabledProperty);
    }

    public static void SetIsEnabled(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsEnabledProperty, value);
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Border border && e.NewValue is true) Apply(border, 6, 3, Color.FromRgb(0xE7, 0xE7, 0xEE), Color.FromRgb(0x87, 0xAB, 0xCC));
    }

    /// <summary>Gradient border rotating around the element (start colour → highlight → start colour).</summary>
    public static void Apply(Border border, double thickness, double secondsPerTurn, Color start, Color highlight)
    {
        ArgumentNullException.ThrowIfNull(border);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            SpreadMethod = GradientSpreadMethod.Repeat,
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        brush.GradientStops.Add(new GradientStop(start, 0.0));
        brush.GradientStops.Add(new GradientStop(start, 0.3));
        brush.GradientStops.Add(new GradientStop(highlight, 0.5));
        brush.GradientStops.Add(new GradientStop(start, 0.7));
        brush.GradientStops.Add(new GradientStop(start, 1.0));

        var rotate = new RotateTransform(0, 0.5, 0.5);
        brush.RelativeTransform = rotate;
        border.BorderThickness = new Thickness(thickness);
        border.BorderBrush = brush;
        rotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(secondsPerTurn)) { RepeatBehavior = RepeatBehavior.Forever });
    }
}
