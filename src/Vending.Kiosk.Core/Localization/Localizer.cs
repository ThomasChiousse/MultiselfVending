using System.ComponentModel;
using System.Globalization;
using System.Resources;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Vending.Kiosk.Core.Localization;

public sealed record Language(string Culture, string NativeName)
{
    /// <summary>"FR", "EN"... for compact language buttons.</summary>
    public string Code => CultureInfo.GetCultureInfo(Culture).TwoLetterISOLanguageName.ToUpperInvariant();
}

/// <summary>
/// Interface texts from Resources/Strings*.resx (French is the neutral file; adding a language = adding
/// Strings.xx.resx, no code). XAML binds to the indexer: <c>{Binding [Cart.Title], Source={x:Static ...}}</c>.
/// Prices are always shown in euros, formatted for the current language.
/// </summary>
public sealed class Localizer : ObservableObject
{
    private static readonly ResourceManager Resources = new("Vending.Kiosk.Core.Resources.Strings", typeof(Localizer).Assembly);
    private CultureInfo _culture;
    private NumberFormatInfo _money;

    public Localizer(IEnumerable<string> available, string defaultCulture)
    {
        var cultures = available.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (cultures.Count == 0) cultures = [defaultCulture, "en-GB"];
        if (!cultures.Contains(defaultCulture, StringComparer.OrdinalIgnoreCase)) cultures.Insert(0, defaultCulture);
        Languages = cultures.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => new Language(c, CultureInfo.GetCultureInfo(c).NativeName)).ToList();
        DefaultCulture = defaultCulture;
        (_culture, _money) = Make(defaultCulture);
    }

    public IReadOnlyList<Language> Languages { get; }
    public string DefaultCulture { get; }
    public CultureInfo Culture => _culture;

    /// <summary>Two-letter code used for catalogue texts ("fr", "en").</summary>
    public string CatalogLanguage => _culture.TwoLetterISOLanguageName;

    public event EventHandler? CultureChanged;

    public string this[string key] => Resources.GetString(key, _culture) ?? $"[{key}]";

    public string Format(string key, params object[] args) => string.Format(_culture, this[key], args);

    public string Money(decimal amount) => amount.ToString("C", _money);

    public void SetCulture(string culture)
    {
        if (string.Equals(culture, _culture.Name, StringComparison.OrdinalIgnoreCase)) return;
        (_culture, _money) = Make(culture);
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnPropertyChanged(nameof(Culture));
        CultureChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Reset() => SetCulture(DefaultCulture);

    private static (CultureInfo, NumberFormatInfo) Make(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        var money = (NumberFormatInfo)culture.NumberFormat.Clone();
        money.CurrencySymbol = "€";
        if (culture.TwoLetterISOLanguageName != "fr")
        {
            money.CurrencyPositivePattern = 0; // €2.50
        }
        return (culture, money);
    }
}
