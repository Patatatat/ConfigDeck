using System.Collections.ObjectModel;
using Avalonia.Threading;

namespace ConfigDeck.App.Services;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error
}

public sealed class ToastMessage
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public ToastKind Kind { get; init; } = ToastKind.Info;
}

public sealed class NotificationService
{
    public ObservableCollection<ToastMessage> Toasts { get; } = [];

    public void Show(string message, ToastKind kind = ToastKind.Info, string? title = null, int durationMs = 4500)
    {
        var toast = new ToastMessage
        {
            Title = title ?? kind switch
            {
                ToastKind.Success => "Success",
                ToastKind.Warning => "Warning",
                ToastKind.Error => "Error",
                _ => "Info"
            },
            Message = message,
            Kind = kind
        };

        void AddToast()
        {
            Toasts.Add(toast);
            if (Toasts.Count > 4)
            {
                Toasts.RemoveAt(0);
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            AddToast();
        }
        else
        {
            Dispatcher.UIThread.Post(AddToast);
        }

        if (durationMs > 0)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(durationMs).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() => Dismiss(toast.Id));
            });
        }
    }

    public void Dismiss(string id)
    {
        var item = Toasts.FirstOrDefault(t => t.Id == id);
        if (item is not null)
        {
            Toasts.Remove(item);
        }
    }
}
