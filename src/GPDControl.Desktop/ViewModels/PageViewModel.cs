using CommunityToolkit.Mvvm.ComponentModel;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public abstract partial class PageViewModel : ObservableObject
{
    protected PageViewModel(DaemonClient client)
    {
        Client = client;
    }

    public DaemonClient Client { get; }
    public abstract string Title { get; }
    public abstract string Subtitle { get; }

    public virtual void ApplySnapshot(Snapshot snapshot) { }
    public virtual Task ActivateAsync() => Task.CompletedTask;
    public virtual Task DeactivateAsync() => Task.CompletedTask;
}

public sealed class NavItem
{
    public required string Name { get; init; }
    public required string Glyph { get; init; }
    public required PageViewModel Page { get; init; }
}
