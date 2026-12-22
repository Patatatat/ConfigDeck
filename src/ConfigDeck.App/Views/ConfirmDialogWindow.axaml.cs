using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ConfigDeck.App.Views;

public partial class ConfirmDialogWindow : Window
{
    public ConfirmDialogWindow() : this("Confirm", "Are you sure?", "Confirm", "Cancel", null, false)
    {
    }

    public ConfirmDialogWindow(
        string title,
        string message,
        string primaryLabel,
        string cancelLabel,
        string? secondaryActionLabel,
        bool isDanger)
    {
        InitializeComponent();

        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        PrimaryButton.Content = primaryLabel;
        CancelButton.Content = cancelLabel;

        if (isDanger)
        {
            PrimaryButton.Classes.Remove("primary");
            PrimaryButton.Classes.Add("danger");
        }

        if (!string.IsNullOrWhiteSpace(secondaryActionLabel))
        {
            SecondaryActionButton.Content = secondaryActionLabel;
            SecondaryActionButton.IsVisible = true;
        }
    }

    private void OnPrimaryClick(object? sender, RoutedEventArgs e) => Close("primary");
    private void OnSecondaryClick(object? sender, RoutedEventArgs e) => Close("secondary");
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close("cancel");
}
