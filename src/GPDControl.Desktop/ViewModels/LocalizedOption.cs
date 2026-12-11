using CommunityToolkit.Mvvm.ComponentModel;
using GPDControl.Desktop.Services;

namespace GPDControl.Desktop.ViewModels;

/// <summary>
/// A ComboBox option whose label follows the active UI language. The option
/// objects live as long as their ViewModel, so the event subscription needs no
/// explicit disposal.
/// </summary>
public abstract class LocalizedOption<T> : ObservableObject
{
    private readonly Func<AppStrings, string> _labelFactory;

    public T Value { get; }

    public string Label => _labelFactory(AppStrings.Current);

    protected LocalizedOption(T value, Func<AppStrings, string> labelFactory)
    {
        Value = value;
        _labelFactory = labelFactory;
        AppStrings.Current.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => OnPropertyChanged(nameof(Label));
}
