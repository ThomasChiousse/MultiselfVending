using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vending.Kiosk.Converters;

/// <summary>
/// Turns a catalogue picture path ("chips.png") into an image from the media folder; null when missing,
/// so the view shows its placeholder. With ConverterParameter=logo the path is relative to the kiosk folder
/// and a missing logo falls back to the "LOGO" placeholder.
/// </summary>
public sealed class MediaImageConverter : IValueConverter
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lazy<ImageSource> LogoPlaceholder = new(() =>
        Load(new Uri("pack://application:,,,/Assets/Images/logo_holder.png"))!);

    /// <summary>Absolute folder of catalogue pictures, set at start-up from configuration.</summary>
    public static string ImageFolder { get; set; } = AppContext.BaseDirectory;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isLogo = string.Equals(parameter as string, "logo", StringComparison.OrdinalIgnoreCase);
        var fromApp = isLogo || string.Equals(parameter as string, "app", StringComparison.OrdinalIgnoreCase);
        ImageSource? image = null;
        if (value is string { Length: > 0 } path)
        {
            // Only found pictures are kept: a missing one may be downloaded from the media server a bit later.
            var key = (fromApp ? "app:" : "") + path;
            if (!Cache.TryGetValue(key, out image))
            {
                image = Resolve(path, fromApp);
                if (image is not null) Cache[key] = image;
            }
        }
        return image ?? (isLogo ? LogoPlaceholder.Value : null);
    }

    private static BitmapImage? Resolve(string path, bool fromApp)
    {
        var full = Path.IsPathRooted(path) ? path : Path.Combine(fromApp ? AppContext.BaseDirectory : ImageFolder, path);
        return File.Exists(full) ? Load(new Uri(full)) : null;
    }

    private static BitmapImage? Load(Uri uri)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = uri;
            image.CacheOption = BitmapCacheOption.OnLoad; // do not keep the file locked (sync may replace it)
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
