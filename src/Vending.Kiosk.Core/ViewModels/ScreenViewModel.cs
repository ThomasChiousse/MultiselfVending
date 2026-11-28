using CommunityToolkit.Mvvm.ComponentModel;
using Vending.Kiosk.Core.Localization;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>Base for screens and overlays: refreshes every text when the language changes.</summary>
public abstract class ScreenViewModel : ObservableObject, IDisposable
{
    protected ScreenViewModel(Localizer localizer)
    {
        L = localizer ?? throw new ArgumentNullException(nameof(localizer));
        L.CultureChanged += OnCultureChangedInternal;
    }

    public Localizer L { get; }

    /// <summary>False on screens where an inactive customer must not be sent home (payment, dispensing).</summary>
    public virtual bool AllowsInactivityTimeout => true;

    private void OnCultureChangedInternal(object? sender, EventArgs e)
    {
        OnCultureChanged();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Rebuild lists whose items hold translated text.</summary>
    protected virtual void OnCultureChanged() { }

    public virtual void Dispose()
    {
        L.CultureChanged -= OnCultureChangedInternal;
        GC.SuppressFinalize(this);
    }
}
