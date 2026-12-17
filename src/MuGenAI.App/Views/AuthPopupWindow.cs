using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using MuGenAI.Core.Models;
using MuGenAI.Core.Services;
using Xilium.CefGlue;

namespace MuGenAI.App.Views;

// Jendela popup autentikasi OAuth yang berbagi CefRequestContext dengan layanan induk (fail-closed pada izin media).
public sealed class AuthPopupWindow : Window
{
    private readonly MuGenAI.App.Browser.CefBrowserHost _browserHost;

    public AuthPopupWindow(
        ServiceDefinition service,
        CefRequestContext requestContext,
        string profileDirectory,
        string downloadsDirectory,
        LogHub logHub,
        AppSettings settings,
        string initialAddress)
    {
        Title = $"{service.DisplayName} Sign In — MuGenAI-CEF";
        Width = 900;
        Height = 680;
        MinWidth = 640;
        MinHeight = 480;
        CanResize = true;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#0d1117"));

        try
        {
            var iconUri = new Uri("avares://MuGenAI-CEF/Assets/appicon.png");
            if (AssetLoader.Exists(iconUri))
            {
                using var stream = AssetLoader.Open(iconUri);
                Icon = new WindowIcon(new Bitmap(stream));
            }
        }
        catch
        {
            // Ikon popup bersifat opsional.
        }

        _browserHost = new MuGenAI.App.Browser.CefBrowserHost(
            service,
            profileDirectory,
            downloadsDirectory,
            logHub,
            initialZoom: 1.0,
            settings: settings,
            sharedRequestContext: requestContext,
            isAuthPopup: true,
            initialAddress: initialAddress);
        Content = _browserHost;
        Closed += (_, _) => _browserHost.Dispose();
        Opened += (_, _) => Dispatcher.UIThread.Post(async () =>
        {
            if (!await _browserHost.EnsureInitializedAsync())
                Close();
        });
    }

    public async Task<bool> CloseBrowserAsync(TimeSpan? timeout = null)
    {
        var closed = await _browserHost.CloseBrowserAsync(timeout);
        if (closed)
            Dispatcher.UIThread.Post(Close);
        return closed;
    }
}
