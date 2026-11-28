using System.Collections.ObjectModel;

namespace Vending.Domain.Common;

/// <summary>
/// A piece of catalogue text (product name, description...) in several languages.
/// UI strings live in resource files; this is only for data the operator types in the backoffice.
/// </summary>
public sealed class LocalizedText
{
    public const string DefaultCulture = "fr";

    private readonly Dictionary<string, string> _values;

    public LocalizedText(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
    }

    public static LocalizedText French(string value) => new(new Dictionary<string, string> { [DefaultCulture] = value });

    public IReadOnlyDictionary<string, string> Values => new ReadOnlyDictionary<string, string>(_values);

    /// <summary>
    /// Returns the text for <paramref name="culture"/> ("en-GB" falls back to "en"), then French, then any value.
    /// </summary>
    public string Get(string culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (_values.TryGetValue(culture, out var exact)) return exact;
        var dash = culture.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && _values.TryGetValue(culture[..dash], out var neutral)) return neutral;
        if (_values.TryGetValue(DefaultCulture, out var fr)) return fr;
        return _values.Values.FirstOrDefault() ?? string.Empty;
    }

    public override string ToString() => Get(DefaultCulture);
}
