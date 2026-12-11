using CommunityToolkit.Mvvm.ComponentModel;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public abstract partial class PageViewModel : ObservableObject
{
    protected PageViewModel(DaemonClient client)
    {
        Client = client;
        AppStrings.Current.LanguageChanged += OnLanguageChanged;
    }

    public DaemonClient Client { get; }
    public AppStrings Strings { get; } = AppStrings.Current;
    public abstract string Title { get; }
    public abstract string Subtitle { get; }

    protected virtual void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
    }

    public virtual void ApplySnapshot(Snapshot snapshot) { }
    public virtual Task ActivateAsync() => Task.CompletedTask;
    public virtual Task DeactivateAsync() => Task.CompletedTask;
}

public sealed partial class NavItem : ObservableObject
{
    [ObservableProperty] private string _name = "";
    public required string Glyph { get; init; }
    public required PageViewModel Page { get; init; }
}
