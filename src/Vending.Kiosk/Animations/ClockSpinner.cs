using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Vending.Kiosk.Animations;

/// <summary>A clock face whose hands keep turning: "something is happening, please wait".</summary>
public sealed class ClockSpinner : Grid
{
    public ClockSpinner()
    {
        Width = Height = 180;
        var c1 = new SolidColorBrush(Color.FromRgb(0x87, 0xAB, 0xCC));
        var c4 = new SolidColorBrush(Color.FromRgb(0x4E, 0x4E, 0x4E));
        Children.Add(new Ellipse { Stroke = c1, StrokeThickness = 12, Fill = Brushes.White });
        for (var i = 0; i < 12; i++)
            Children.Add(new Rectangle
            {
                Width = 6, Height = i % 3 == 0 ? 20 : 12, Fill = c4, RadiusX = 3, RadiusY = 3,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0),
                RenderTransformOrigin = new Point(0.5, (90 - 18) / (i % 3 == 0 ? 20.0 : 12.0)),
                RenderTransform = new RotateTransform(i * 30),
            });
        Children.Add(Hand(c4, 10, 46, TimeSpan.FromSeconds(12)));  // hour hand
        Children.Add(Hand(c1, 6, 66, TimeSpan.FromSeconds(1.5)));  // minute hand
        Children.Add(new Ellipse { Width = 22, Height = 22, Fill = c4 });
    }

    private static Rectangle Hand(Brush brush, double width, double length, TimeSpan turn)
    {
        var rotate = new RotateTransform(0);
        var hand = new Rectangle
        {
            Width = width, Height = length, Fill = brush, RadiusX = width / 2, RadiusY = width / 2,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 90 - length, 0, 0),
            RenderTransformOrigin = new Point(0.5, 1), RenderTransform = rotate,
        };
        rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, turn) { RepeatBehavior = RepeatBehavior.Forever });
        return hand;
    }
}
