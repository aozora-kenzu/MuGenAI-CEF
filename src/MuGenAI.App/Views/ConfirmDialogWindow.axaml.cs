using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace MuGenAI.App.Views;

// Modal konfirmasi kustom bergaya GitHub Dark (Window terpisah agar tidak tertutup airspace WebView2).
// Mendukung gaya destruktif (merah) maupun konfirmasi izin/persetujuan (biru).
public sealed partial class ConfirmDialogWindow : Window
{
    public ConfirmDialogWindow()
    {
        InitializeComponent();
    }

    public ConfirmDialogWindow(
        string title,
        string message,
        string confirmLabel = "Confirm",
        string cancelLabel = "Cancel",
        bool isDanger = true)
        : this()
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButtonText.Text = confirmLabel;
        CancelButton.Content = cancelLabel;

        if (!isDanger)
        {
            var blue = new SolidColorBrush(Color.Parse("#58a6ff"));
            var blueSoft = new SolidColorBrush(Color.Parse("#1a2638"));
            BadgeBorder.Background = blueSoft;
            BadgeBorder.BorderBrush = blue;
            BadgeIcon.IconName = "information-circle";
            BadgeIcon.Foreground = blue;

            ConfirmButton.Classes.Remove("btn-danger");
            ConfirmButton.Classes.Add("btn-primary");
            ConfirmButtonIcon.IconName = "checkmark-circle-02";
            ConfirmButtonIcon.Foreground = Brushes.White;
        }
    }

    public bool IsConfirmed { get; private set; }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        IsConfirmed = false;
        Close(false);
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        IsConfirmed = true;
        Close(true);
    }
}
