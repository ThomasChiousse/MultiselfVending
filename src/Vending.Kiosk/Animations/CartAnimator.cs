using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Vending.Kiosk.Animations;

/// <summary>
/// Port of the old CartAnimationHelper: a picture of the product flies to the cart icon, shrinking and fading,
/// then the cart icon "bounces". The main window gives the animation layer; the catalogue gives the cart icon.
/// Any button tagged "AddToCart" triggers it (see MainWindow), from the element tagged "Card" around it.
/// </summary>
public static class CartAnimator
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(800);

    /// <summary>Full-window canvas above everything (overlays included), not hit-testable.</summary>
    public static Canvas? Layer { get; set; }

    /// <summary>The cart icon currently on screen, or null.</summary>
    public static FrameworkElement? Target { get; set; }

    public static void FlyToCart(FrameworkElement source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var layer = Layer;
        var target = Target;
        if (layer is null || target is null || !source.IsVisible || !target.IsVisible || source.ActualWidth < 1 || source.ActualHeight < 1)
            return;

        // Snapshot now: the card is rebuilt as soon as the cart changes.
        var clone = Snapshot(source);
        var start = source.TransformToVisual(layer).Transform(new Point(0, 0));
        var end = target.TransformToVisual(layer).Transform(new Point(0, 0));
        end.X += (target.ActualWidth - clone.Width) / 2;
        end.Y += (target.ActualHeight - clone.Height) / 2;

        Canvas.SetLeft(clone, start.X);
        Canvas.SetTop(clone, start.Y);
        var scale = new ScaleTransform(1, 1);
        clone.RenderTransform = scale;
        clone.RenderTransformOrigin = new Point(0.5, 0.5);
        layer.Children.Add(clone);

        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        var moveX = new DoubleAnimation(start.X, end.X, Duration) { EasingFunction = ease };
        var moveY = new DoubleAnimation(start.Y, end.Y, Duration) { EasingFunction = ease };
        var shrink = new DoubleAnimation(1.0, 0.25, Duration) { EasingFunction = ease };
        var fade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(250)) { BeginTime = TimeSpan.FromMilliseconds(600) };
        moveX.Completed += (_, _) =>
        {
            layer.Children.Remove(clone);
            Bounce(target);
        };

        clone.BeginAnimation(Canvas.LeftProperty, moveX);
        clone.BeginAnimation(Canvas.TopProperty, moveY);
        clone.BeginAnimation(UIElement.OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
    }

    /// <summary>Short pulse of the cart icon when the product "lands".</summary>
    private static void Bounce(FrameworkElement target)
    {
        if (target.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale = new ScaleTransform(1, 1);
            target.RenderTransform = scale;
            target.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        var pulse = new DoubleAnimation(1.0, 1.3, TimeSpan.FromMilliseconds(140)) { AutoReverse = true };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
    }

    private static Image Snapshot(FrameworkElement element)
    {
        // Rendered at the element's layout size (the Viewbox scaling is applied by the layer itself).
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        bitmap.Render(visual);
        bitmap.Freeze();
        return new Image { Source = bitmap, Width = element.ActualWidth, Height = element.ActualHeight, Stretch = Stretch.Fill, IsHitTestVisible = false };
    }
}
