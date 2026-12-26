using CommunityToolkit.Mvvm.ComponentModel;

namespace POSAI.App.Infrastructure;

/// <summary>
/// Marker base for view models. We use CommunityToolkit.Mvvm
/// ([ObservableProperty] / [RelayCommand]) on every concrete VM, so
/// this class is intentionally light — it just gives us a place to
/// hang common helpers later (e.g. <c>SetBusy</c>, error surfacing).
/// </summary>
public abstract partial class ViewModelBase : ObservableObject
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isStatusError;

    partial void OnStatusMessageChanged(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            IsStatusError = false;
            return;
        }

        var lower = value.ToLowerInvariant();
        IsStatusError = lower.Contains("required") ||
                        lower.Contains("must") ||
                        lower.Contains("cannot") ||
                        lower.Contains("failed") ||
                        lower.Contains("invalid") ||
                        lower.Contains("error") ||
                        lower.Contains("first") ||
                        lower.Contains("no ") ||
                        lower.Contains("not found") ||
                        lower.Contains("please select") ||
                        lower.Contains("empty");
    }
}
