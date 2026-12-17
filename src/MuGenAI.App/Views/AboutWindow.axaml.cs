using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MuGenAI.App.ViewModels;

namespace MuGenAI.App.Views;

// Modal About bergaya kartu GitHub Dark dengan kartu Application Update dan metadata kunci-nilai tanpa underline.
public sealed partial class AboutWindow : Window
{
    private readonly MainViewModel _vm;

    public AboutWindow(MainViewModel viewModel)
    {
        _vm = viewModel;
        DataContext = viewModel;
        InitializeComponent();
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private async void OnCheckUpdatesClick(object? sender, RoutedEventArgs e) =>
        await _vm.TriggerCheckForUpdatesAsync();

    private async void OnUpdateAndRestartClick(object? sender, RoutedEventArgs e) =>
        await _vm.TriggerUpdateAndRestartAsync();

    private void OnRestartAppClick(object? sender, RoutedEventArgs e)
    {
        Close();
        _vm.TriggerRestartApp();
    }

    private void OnEmailClick(object? sender, RoutedEventArgs e) => OpenExternal(_vm.EmailUrl);
    private void OnWebsiteClick(object? sender, RoutedEventArgs e) => OpenExternal(_vm.WebsiteUrl);
    private void OnTelegramClick(object? sender, RoutedEventArgs e) => OpenExternal(_vm.TelegramUrl);
    private void OnGitHubRepoClick(object? sender, RoutedEventArgs e) => OpenExternal(_vm.GitHubRepoUrl);
    private void OnGitHubProfileClick(object? sender, RoutedEventArgs e) => OpenExternal(_vm.GitHubProfileUrl);
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OpenExternal(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _vm.LogHub.Warn($"Could not open external link: {ex.Message}");
        }
    }
}
