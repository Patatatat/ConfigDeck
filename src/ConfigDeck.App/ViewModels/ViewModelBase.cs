using CommunityToolkit.Mvvm.ComponentModel;

namespace ConfigDeck.App.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
    public virtual Task LoadAsync() => Task.CompletedTask;
}
