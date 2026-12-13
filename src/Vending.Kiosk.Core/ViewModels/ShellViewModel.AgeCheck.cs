using Vending.Domain.Catalog;
using Vending.Kiosk.Core.Infrastructure;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// Age-restricted products: a logged-in customer (age checked when the account was created) may buy them all;
/// otherwise the ICU camera must have estimated the customer's age, with a margin. A silent scan runs when the
/// order starts; adding or opening a restricted product without proof opens the age popup, and the action goes
/// on by itself once the customer has logged in or passed a scan.
/// </summary>
public sealed partial class ShellViewModel
{
    private int? _estimatedAge;
    private int _ageScans;
    private CancellationTokenSource? _backgroundScan;
    private ScreenViewModel? _overlayBeforeAgeCheck;
    private Action? _afterLoginForAge;

    public bool HasAgeCamera => Context.AgeCamera is not null;

    /// <summary>Highest age the camera estimated during this visit (null = none).</summary>
    public int? EstimatedAge => _estimatedAge;

    public int AgeScansLeft => Math.Max(0, Context.Options.AgeCheck.IcuMaxAttempts - _ageScans);

    private int IcuMargin => Math.Max(0, Context.Options.AgeCheck.IcuEstimatedAgeThreshold - 18);

    /// <summary>The customer may add / open this product now.</summary>
    public bool CanBuy(Product product)
    {
        ArgumentNullException.ThrowIfNull(product);
        if (product.MinimumAge is not { } min || min <= 0 || IsLoggedIn) return true;
        return _estimatedAge is { } age && age >= min + IcuMargin;
    }

    /// <summary>Runs <paramref name="action"/> right away when allowed, otherwise after the age popup succeeds.</summary>
    public void WithAgeCheck(Product product, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CanBuy(product))
        {
            action();
            return;
        }
        Context.Log?.AgeCheckAsked(product.Id, product.MinimumAge ?? 0);
        _overlayBeforeAgeCheck = Overlay is AgeCheckViewModel ? _overlayBeforeAgeCheck : Overlay;
        Overlay = new AgeCheckViewModel(this, product, action);
    }

    /// <summary>Closes the age popup, back to what was open under it; <paramref name="then"/> runs when allowed.</summary>
    internal void EndAgeCheck(AgeCheckViewModel popup, Action? then)
    {
        if (!ReferenceEquals(Overlay, popup)) return;
        Overlay = _overlayBeforeAgeCheck;
        _overlayBeforeAgeCheck = null;
        popup.Dispose();
        (Current as IRefreshable)?.Refresh();
        then?.Invoke();
    }

    /// <summary>"Se connecter" from the age popup: login screen, then back to the catalogue and the action.</summary>
    internal void LoginForAge(AgeCheckViewModel popup, Action action)
    {
        // An action inside another popup (menu, suggestions) cannot be resumed once that popup is gone.
        _afterLoginForAge = _overlayBeforeAgeCheck is null ? action : null;
        _overlayBeforeAgeCheck?.Dispose();
        _overlayBeforeAgeCheck = null;
        if (ReferenceEquals(Overlay, popup)) Overlay = null;
        popup.Dispose();
        var pending = _afterLoginForAge;
        ShowLogin();
        _afterLoginForAge = pending;
    }

    private Action? TakeActionWaitingForLogin()
    {
        var pending = _afterLoginForAge;
        _afterLoginForAge = null;
        return pending;
    }

    /// <summary>Called after a successful login: the action that needed it goes on.</summary>
    private void ResumeAfterLogin(Action? waiting)
    {
        if (Overlay is AgeCheckViewModel popup) popup.Allowed();
        else waiting?.Invoke();
    }

    /// <summary>Scan started from the popup: counts as an attempt. Returns the estimate (null = no face).</summary>
    internal async Task<int?> ScanAgeAsync()
    {
        if (Context.AgeCamera is not { } camera) return null;
        _backgroundScan?.Cancel();
        _ageScans++;
        var estimate = await camera.EstimateAsync(TimeSpan.FromSeconds(Context.Options.AgeCheck.IcuScanSeconds)).ConfigureAwait(true);
        RecordAge(estimate?.Age, "popup");
        return estimate?.Age;
    }

    private void RecordAge(int? age, string how)
    {
        Context.Log?.AgeEstimated(how, age);
        if (age is { } a && (_estimatedAge is null || a > _estimatedAge)) _estimatedAge = a;
    }

    /// <summary>Order start: silent scan while the customer looks at the catalogue.</summary>
    private void StartBackgroundAgeScan()
    {
        var seconds = Context.Options.AgeCheck.IcuBackgroundScanSeconds;
        if (Context.AgeCamera is not { } camera || seconds <= 0 || IsLoggedIn) return;
        _backgroundScan?.Cancel();
        var cts = _backgroundScan = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            int? age;
            try
            {
                age = (await camera.EstimateAsync(TimeSpan.FromSeconds(seconds), cts.Token).ConfigureAwait(false))?.Age;
            }
            catch (OperationCanceledException)
            {
                return;
            }
#pragma warning disable CA1031 // a failed silent scan changes nothing: the popup offers another way
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Context.Log?.AccountProblem("background age scan", ex.Message);
                return;
            }
            Ui.Post(() =>
            {
                if (cts.IsCancellationRequested) return;
                RecordAge(age, "order start");
                (Current as IRefreshable)?.Refresh();
            });
        });
    }

    private void EndAgeSession()
    {
        _backgroundScan?.Cancel();
        _backgroundScan = null;
        _estimatedAge = null;
        _ageScans = 0;
        _overlayBeforeAgeCheck = null;
        _afterLoginForAge = null;
    }
}
