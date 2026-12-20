using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using MuGenAI.App.Services;
using MuGenAI.App.Views;
using MuGenAI.Core.Models;
using MuGenAI.Core.Services;
using Xilium.CefGlue;

namespace MuGenAI.App.Browser;

public sealed class CefBrowserHost : NativeControlHost, IBrowserHost
{
    private const string ActivityMessageName = "MuGenAI.Activity";
    private static readonly CefColor GitHubDarkColor = new(255, 13, 17, 23);

    private const string ActivityObserverScript = """
        (() => {
            if (window.__mugenaiObserverInstalled) return;
            window.__mugenaiObserverInstalled = true;
            const postEvent = (type, reason) => {
                try {
                    window.__mugenaiNative?.postMessage(JSON.stringify({ type, reason }));
                } catch {}
            };
            try {
                // Virtualisasi Web Notification agar selalu diteruskan ke WindowsToastService milik MuGenAI-CEF
                // tanpa memanggil NativeNotification Chromium (mencegah toast ganda berlogo Chrome).
                const NotificationShim = function(title, options) {
                    const opts = options && typeof options === 'object' ? options : {};
                    this.title = String(title ?? '');
                    this.body = String(opts.body ?? '');
                    this.icon = String(opts.icon ?? '');
                    this.tag = String(opts.tag ?? '');
                    this.data = opts.data ?? null;
                    this.onclick = null;
                    this.onclose = null;
                    this.onerror = null;
                    this.onshow = null;
                    this.close = () => {
                        try { this.onclose?.(new Event('close')); } catch {}
                    };
                    this.addEventListener = () => {};
                    this.removeEventListener = () => {};
                    this.dispatchEvent = () => false;
                    postEvent('attention_required', 'web_notification');
                };
                Object.defineProperty(NotificationShim, 'permission', {
                    get: () => 'granted',
                    configurable: true
                });
                NotificationShim.requestPermission = (callback) => {
                    try {
                        if (typeof callback === 'function') callback('granted');
                    } catch {}
                    return Promise.resolve('granted');
                };
                Object.defineProperty(window, 'Notification', {
                    value: NotificationShim,
                    writable: true,
                    configurable: true
                });

                if (typeof ServiceWorkerRegistration === 'function' &&
                    ServiceWorkerRegistration.prototype &&
                    typeof ServiceWorkerRegistration.prototype.showNotification === 'function') {
                    ServiceWorkerRegistration.prototype.showNotification = function() {
                        postEvent('attention_required', 'web_notification');
                        return Promise.resolve();
                    };
                }
            } catch {}

            let busySince = 0;
            let idleSince = 0;
            let lastAttentionAt = 0;
            let bgTimer = null;
            const approvePattern = /^(allow|approve|confirm|grant|accept|permit|continue)$/i;
            const stopSelector = 'button[aria-label*="Stop" i], button[aria-label*="Hentikan" i], [role="button"][aria-label*="Stop" i]';
            const isVisible = el => !!el && (typeof el.checkVisibility === 'function'
                ? el.checkVisibility()
                : el.offsetParent !== null || getComputedStyle(el).position === 'fixed');
            const isBusy = () => {
                const busy = document.querySelector('[aria-busy="true"]');
                return (busy && isVisible(busy)) || isVisible(document.querySelector(stopSelector));
            };
            const hasApprovalDialog = () => {
                for (const dialog of document.querySelectorAll('[role="dialog"],[role="alertdialog"]')) {
                    if (!isVisible(dialog)) continue;
                    for (const button of dialog.querySelectorAll('button,[role="button"]')) {
                        const text = (button.textContent || button.getAttribute('aria-label') || '').trim();
                        if (text.length > 0 && text.length <= 32 && approvePattern.test(text)) return true;
                    }
                }
                return false;
            };
            const tick = () => {
                try {
                    const now = Date.now();
                    if (isBusy()) {
                        if (!busySince) busySince = now;
                        idleSince = 0;
                    } else if (busySince) {
                        if (!idleSince) idleSince = now;
                        else if (now - idleSince >= 900) {
                            const duration = idleSince - busySince;
                            busySince = idleSince = 0;
                            if (duration >= 1200) postEvent('task_completed', 'response_finished');
                        }
                    }
                    if (hasApprovalDialog() && now - lastAttentionAt >= 6000) {
                        lastAttentionAt = now;
                        postEvent('attention_required', 'approval_prompt');
                    }
                } catch {}
            };
            window.__mugenaiSetBackgroundMode = isBackground => {
                if (isBackground && bgTimer === null) {
                    tick();
                    bgTimer = setInterval(tick, 1500);
                } else if (!isBackground && bgTimer !== null) {
                    clearInterval(bgTimer);
                    bgTimer = null;
                    busySince = idleSince = 0;
                }
            };
            const motionStyle = document.createElement('style');
            motionStyle.id = '__mugenaiReducedMotion';
            document.documentElement.appendChild(motionStyle);
            window.__mugenaiSetReducedMotion = enabled => {
                motionStyle.textContent = enabled
                    ? '*,*::before,*::after{scroll-behavior:auto!important;animation-duration:.01ms!important;animation-iteration-count:1!important;transition-duration:.01ms!important}'
                    : '';
            };
        })();
        """;

    private readonly string _profileDirectory;
    private readonly string _downloadsDirectory;
    private readonly LogHub _logHub;
    private readonly AppSettings _settings;
    private readonly bool _isAuthPopup;
    private readonly bool _ownsRequestContext;
    private readonly object _stateSync = new();
    private readonly List<AuthPopupWindow> _authPopups = [];
    private readonly Dictionary<uint, string> _activeDownloadPaths = [];
    private readonly ConcurrentDictionary<(string Host, CefMediaAccessPermissionTypes Permissions), bool> _mediaPermissions = new();
    private readonly Queue<DateTimeOffset> _recentRecoveries = [];
    private readonly SemaphoreSlim _initializationLock = new(1, 1);

    private CefRequestContext? _requestContext;
    private CefBrowser? _browser;
    private CefClient? _client;
    private TaskCompletionSource<bool>? _browserReady;
    private TaskCompletionSource? _browserClosed;
    private NativeWindowHelper.HostWindowSubclass? _subclass;
    private IntPtr _hwnd;
    private string _initialAddress;
    private double _zoomFactor;
    private bool _pendingInitialize;
    private bool _hostVisible = true;
    private bool _isBackgroundMonitoring;
    private bool _reducedMotion;
    private bool _forceSmoothAnimations;
    private bool _sleepWhenHidden;
    private bool _countedAsActiveBrowser;
    private bool _disposed;

    public CefBrowserHost(
        ServiceDefinition service,
        string profileDirectory,
        string downloadsDirectory,
        LogHub logHub,
        double initialZoom = 1.0,
        AppSettings? settings = null,
        CefRequestContext? sharedRequestContext = null,
        bool isAuthPopup = false,
        string? initialAddress = null)
    {
        Service = service;
        _profileDirectory = profileDirectory;
        _downloadsDirectory = downloadsDirectory;
        _logHub = logHub;
        _settings = settings ?? new AppSettings();
        _requestContext = sharedRequestContext;
        _ownsRequestContext = sharedRequestContext is null;
        _isAuthPopup = isAuthPopup;
        _zoomFactor = Math.Clamp(initialZoom, 0.5, 2.0);
        _reducedMotion = _settings.ReducedMotion;
        _forceSmoothAnimations = _settings.ForceSmoothAnimations;
        _sleepWhenHidden = _settings.SleepInactiveTab;
        _initialAddress = initialAddress ?? service.HomeUrl;
        CurrentUrl = _initialAddress;
    }

    public ServiceDefinition Service { get; }
    public Control View => this;
    public string CurrentUrl { get; private set; }
    public double ZoomFactor => _zoomFactor;
    public bool IsBrowserReady { get; private set; }
    public bool IsInitializing { get; private set; }
    public uint BrowserProcessId => IsBrowserReady ? (uint)Environment.ProcessId : 0;

    public event EventHandler<string>? UrlChanged;
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<string>? DownloadCompleted;
    public event EventHandler<(NotificationSoundKind Kind, string Reason)>? NotificationRequested;
    public event EventHandler<AppShortcutAction>? ShortcutPressed;
    public event EventHandler<string>? RuntimeMissing;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hwnd = NativeWindowHelper.CreateChildHostWindow(parent.Handle);
        _subclass?.Dispose();
        _subclass = new NativeWindowHelper.HostWindowSubclass(_hwnd, RefreshBounds);
        NativeWindowHelper.SetChildWindowVisible(_hwnd, _hostVisible);

        if (_pendingInitialize && !_disposed)
            Dispatcher.UIThread.Post(() => _ = EnsureInitializedAsync());

        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        CloseBrowser(force: true);
        _subclass?.Dispose();
        _subclass = null;
        NativeWindowHelper.SafeDestroyWindow(ref _hwnd);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        RefreshBounds();
    }

    public async Task<bool> EnsureInitializedAsync()
    {
        if (_disposed)
            return false;
        if (IsBrowserReady)
            return true;
        if (_hwnd == IntPtr.Zero)
        {
            _pendingInitialize = true;
            return false;
        }

        await _initializationLock.WaitAsync();
        try
        {
            if (_disposed)
                return false;
            if (IsBrowserReady)
                return true;

            if (!CefRuntimeBootstrap.IsInitialized)
                throw new InvalidOperationException("CEF runtime is not initialized.");

            IsInitializing = true;
            _pendingInitialize = false;
            Directory.CreateDirectory(_profileDirectory);
            Directory.CreateDirectory(_downloadsDirectory);

            _requestContext ??= CreateRequestContext();
            var readyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_stateSync)
            {
                _browserReady = readyTcs;
                _browserClosed = null;
            }
            _client = new BrowserClient(this);

            var bounds = NativeWindowHelper.GetPhysicalBounds(_hwnd, this);
            var windowInfo = CefWindowInfo.Create();
            var browserSettings = new CefBrowserSettings
            {
                BackgroundColor = GitHubDarkColor
            };
            windowInfo.SetAsChild(_hwnd, new CefRectangle(0, 0, bounds.Width, bounds.Height));
            windowInfo.RuntimeStyle = CefRuntimeStyle.Alloy;
            Xilium.CefGlue.CefBrowserHost.CreateBrowser(
                windowInfo,
                _client,
                browserSettings,
                _initialAddress,
                null!,
                _requestContext);

            ReportStatus($"Starting CEF for {Service.DisplayName}...");
            return await readyTcs.Task;
        }
        catch (Exception ex)
        {
            IsBrowserReady = false;
            IsInitializing = false;
            lock (_stateSync)
            {
                _browserReady?.TrySetResult(false);
            }
            var message = $"CEF failed to start for {Service.DisplayName}: {ex.Message}";
            ReportStatus(message, isError: true);
            RuntimeMissing?.Invoke(this, message);
            return false;
        }
        finally
        {
            _initializationLock.Release();
        }
    }

    public void NavigateHome() => Navigate(Service.HomeUrl);

    public void Reload()
    {
        var browser = GetBrowserSnapshot();
        if (browser is not null)
            browser.Reload();
        else
            _ = EnsureInitializedAsync();
    }

    public void GoBack() => GetBrowserSnapshot()?.GoBack();

    public void GoForward() => GetBrowserSnapshot()?.GoForward();

    public void SetZoom(double zoomFactor)
    {
        _zoomFactor = Math.Clamp(zoomFactor, 0.5, 2.0);
        GetBrowserSnapshot()?.GetHost().SetZoomLevel(Math.Log(_zoomFactor, 1.2));
    }

    public void SetHostVisible(bool visible)
    {
        _hostVisible = visible;
        UpdateBrowserVisibility();
    }

    public void RefreshBounds()
    {
        if (_disposed)
            return;

        SyncBounds();
        Dispatcher.UIThread.Post(SyncBounds, DispatcherPriority.Render);
    }

    private void SyncBounds()
    {
        var browser = GetBrowserSnapshot();
        if (browser is null || _hwnd == IntPtr.Zero || !_hostVisible)
            return;

        try
        {
            var bounds = NativeWindowHelper.GetPhysicalBounds(_hwnd, this);
            var host = browser.GetHost();
            var browserHwnd = host.GetWindowHandle();
            if (browserHwnd != IntPtr.Zero)
                NativeWindowHelper.ResizeChildWindow(browserHwnd, bounds.Width, bounds.Height);
            host.WasResized();
        }
        catch (Exception ex)
        {
            _logHub.Warn($"[{Service.DisplayName}] Could not resize CEF host: {ex.Message}");
        }
    }

    public void NotifyWindowMoved()
    {
        try
        {
            GetBrowserSnapshot()?.GetHost().NotifyMoveOrResizeStarted();
        }
        catch (Exception ex)
        {
            _logHub.Warn($"[{Service.DisplayName}] Could not update CEF window position: {ex.Message}");
        }
    }

    public void SetBackgroundMonitoring(bool isBackground)
    {
        _isBackgroundMonitoring = isBackground;
        ExecuteScript($"window.__mugenaiSetBackgroundMode?.({(isBackground ? "true" : "false")});");
    }

    public void ApplyReducedMotion(bool enabled)
    {
        _reducedMotion = enabled;
        if (enabled)
            _forceSmoothAnimations = false;
        ExecuteScript($"window.__mugenaiSetReducedMotion?.({(enabled ? "true" : "false")});");
        ApplyMotionEmulation(GetBrowserSnapshot());
    }

    public void ApplyForceSmoothAnimations(bool enabled)
    {
        _forceSmoothAnimations = enabled;
        if (enabled)
        {
            _reducedMotion = false;
            ExecuteScript("window.__mugenaiSetReducedMotion?.(false);");
        }
        ApplyMotionEmulation(GetBrowserSnapshot());
    }

    public void SetSleepWhenHidden(bool enabled)
    {
        _sleepWhenHidden = enabled;
        UpdateBrowserVisibility();
    }

    public async Task<bool> ClearCacheAsync() => await ResetProfileAsync(clearEntireProfile: false);

    public async Task<bool> ClearSessionAsync() => await ResetProfileAsync(clearEntireProfile: true);

    public async Task<bool> CloseBrowserAsync(TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(15);

        AuthPopupWindow[] popups;
        lock (_stateSync)
            popups = [.. _authPopups];

        var allClosed = true;
        if (popups.Length > 0)
        {
            var popupResults = await Task.WhenAll(popups.Select(popup => popup.CloseBrowserAsync(effectiveTimeout)));
            allClosed = popupResults.All(static closed => closed);
        }

        TaskCompletionSource? closedTcs;
        CefBrowser? browser;
        lock (_stateSync)
        {
            browser = _browser;
            if (browser is null)
                return allClosed;

            _browserClosed ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            closedTcs = _browserClosed;
        }

        CloseBrowser(force: true);
        try
        {
            await closedTcs.Task.WaitAsync(effectiveTimeout);
            return allClosed;
        }
        catch (TimeoutException)
        {
            ReportStatus($"Timed out closing {Service.DisplayName} CEF browser; browser data was kept.", isError: true);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ReleaseAllActiveDownloadReservations();
        AuthPopupWindow[] popups;
        lock (_stateSync)
        {
            popups = [.. _authPopups];
            _authPopups.Clear();
        }

        foreach (var popup in popups)
            Dispatcher.UIThread.Post(popup.Close);

        CloseBrowser(force: true);
        lock (_stateSync)
        {
            if (_ownsRequestContext && _browser is null)
            {
                _requestContext?.Dispose();
                _requestContext = null;
            }
        }
    }

    internal void Navigate(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out _))
            return;

        _initialAddress = address;
        var browser = GetBrowserSnapshot();
        if (browser is not null)
            browser.GetMainFrame().LoadUrl(address);
        else
            _ = EnsureInitializedAsync();
    }

    internal void OnBrowserCreated(CefBrowser browser)
    {
        TaskCompletionSource<bool>? readyTcs;
        lock (_stateSync)
        {
            _browser = browser;
            if (!_countedAsActiveBrowser)
            {
                _countedAsActiveBrowser = true;
                CefRuntimeBootstrap.RegisterActiveBrowser();
            }
            IsBrowserReady = true;
            IsInitializing = false;
            readyTcs = _browserReady;
        }

        browser.GetHost().SetZoomLevel(Math.Log(_zoomFactor, 1.2));
        SuppressNativeChromiumNotifications(browser);
        ApplyMotionEmulation(browser);
        UpdateBrowserVisibility();
        Dispatcher.UIThread.Post(RefreshBounds);
        readyTcs?.TrySetResult(true);
        ReportStatus($"{Service.DisplayName} loaded.", logToHub: false);
    }

    internal void OnBrowserClosed(CefBrowser browser)
    {
        TaskCompletionSource? closedTcs = null;
        TaskCompletionSource<bool>? readyTcs = null;
        CefRequestContext? contextToDispose = null;

        lock (_stateSync)
        {
            if (_browser?.Identifier == browser.Identifier)
            {
                _browser = null;
                if (_countedAsActiveBrowser)
                {
                    _countedAsActiveBrowser = false;
                    CefRuntimeBootstrap.UnregisterActiveBrowser();
                }
                IsBrowserReady = false;
                IsInitializing = false;
                closedTcs = _browserClosed;
                readyTcs = _browserReady;
                if (_disposed && _ownsRequestContext)
                {
                    contextToDispose = _requestContext;
                    _requestContext = null;
                }
            }
        }

        ReleaseAllActiveDownloadReservations();
        closedTcs?.TrySetResult();
        readyTcs?.TrySetResult(false);
        contextToDispose?.Dispose();

        if (_isAuthPopup && !_disposed)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (TopLevel.GetTopLevel(this) is AuthPopupWindow popup)
                    popup.Close();
            });
        }
    }

    internal void OnAddressChanged(CefFrame frame, string address)
    {
        if (!frame.IsMain)
            return;

        CurrentUrl = address;
        UrlChanged?.Invoke(this, address);
    }

    internal void OnLoadStarted(CefBrowser browser, CefFrame frame)
    {
        if (!frame.IsMain)
            return;

        ApplyMotionEmulation(browser);
        ReportStatus($"Loading {Service.DisplayName}...", logToHub: false);
    }

    internal void OnLoadCompleted(CefBrowser browser, CefFrame frame, int statusCode)
    {
        if (!frame.IsMain)
            return;

        if (statusCode is < 200 or >= 400)
            ReportStatus($"{Service.DisplayName} returned HTTP {statusCode}.", isWarning: true);

        ApplyMotionEmulation(browser);
        frame.ExecuteJavaScript(ActivityObserverScript, frame.Url, 1);
        if (_reducedMotion)
            frame.ExecuteJavaScript("window.__mugenaiSetReducedMotion?.(true);", frame.Url, 1);
        if (_isBackgroundMonitoring)
            frame.ExecuteJavaScript("window.__mugenaiSetBackgroundMode?.(true);", frame.Url, 1);

        ReportStatus($"{Service.DisplayName} loaded.", logToHub: false);
    }

    internal void OnLoadError(CefFrame frame, CefErrorCode errorCode, string errorText, string failedUrl)
    {
        if (frame.IsMain && errorCode != CefErrorCode.Aborted)
            ReportStatus($"{Service.DisplayName} navigation failed: {errorText} ({errorCode}).", isWarning: true);
    }

    internal bool OnBeforeBrowse(CefFrame frame, CefRequest request, bool userGesture)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri))
            return true;

        if (uri.Scheme is "http" or "https")
        {
            if (frame.IsMain && !_isAuthPopup && ServicePolicyHelper.ShouldRedirectPostSignInToHome(Service, uri))
            {
                ReportStatus($"Google sign-in completed; returning to {Service.DisplayName}...");
                Dispatcher.UIThread.Post(NavigateHome);
                return true;
            }

            // Hanya navigasi top-level (main frame) ke domain eksternal yang dialihkan ke browser default;
            // subframe/iframe (mis. OAuth widget, reCAPTCHA, media embed) tetap berjalan di dalam halaman.
            if (frame.IsMain && ServicePolicyHelper.ShouldOpenInExternalBrowser(Service, uri))
            {
                Dispatcher.UIThread.Post(() => OpenExternalUri(uri));
                return true;
            }

            return false;
        }

        if (ServicePolicyHelper.IsAllowedExternalUriScheme(uri))
        {
            if (userGesture)
                Dispatcher.UIThread.Post(() => OpenExternalUri(uri));
            else
                ReportStatus($"Blocked programmatic external URI: {uri.Scheme}.", isWarning: true);
            return true;
        }

        if (uri.Scheme is "about" or "blob" or "data")
            return false;

        ReportStatus($"Blocked external URI scheme: {uri.Scheme}.", isWarning: true);
        return true;
    }

    internal void OnPopupRequested(string targetUrl, bool userGesture)
    {
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
        {
            ReportStatus("Blocked popup with an invalid address.", isWarning: true);
            return;
        }

        if (ServicePolicyHelper.ShouldOpenInAuthPopup(Service, uri))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed)
                    return;

                if (_isAuthPopup)
                {
                    Navigate(uri.AbsoluteUri);
                    return;
                }

                OpenAuthPopup(uri);
            });
            return;
        }

        if (ServicePolicyHelper.ShouldOpenInExternalBrowser(Service, uri))
        {
            Dispatcher.UIThread.Post(() => OpenExternalUri(uri));
            return;
        }

        if (userGesture &&
            ServicePolicyHelper.IsAllowedExternalUriScheme(uri))
        {
            Dispatcher.UIThread.Post(() => OpenExternalUri(uri));
            return;
        }

        ReportStatus($"Blocked popup address: {uri.Scheme}.", isWarning: true);
    }

    internal void OnRenderProcessTerminated(CefTerminationStatus status, string error)
    {
        ReportStatus($"{Service.DisplayName} CEF renderer stopped: {status} {error}", isError: true);
        if (_disposed)
            return;

        lock (_stateSync)
        {
            var now = DateTimeOffset.UtcNow;
            while (_recentRecoveries.Count > 0 && now - _recentRecoveries.Peek() > TimeSpan.FromSeconds(30))
                _recentRecoveries.Dequeue();

            if (_recentRecoveries.Count >= 2)
                return;

            _recentRecoveries.Enqueue(now);
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
                Reload();
        });
    }

    internal void OnActivityMessage(CefFrame frame, CefProcessMessage message)
    {
        if (!frame.IsMain ||
            !Uri.TryCreate(frame.Url, UriKind.Absolute, out var uri) ||
            !ServicePolicyHelper.IsServiceHost(Service, uri) ||
            message.Arguments is not { Count: > 0 } arguments)
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(arguments.GetString(0));
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            var reason = root.TryGetProperty("reason", out var reasonElement)
                ? reasonElement.GetString() ?? "activity"
                : "activity";

            if (string.Equals(type, "task_completed", StringComparison.OrdinalIgnoreCase))
                NotificationRequested?.Invoke(this, (NotificationSoundKind.TaskCompleted, reason));
            else if (string.Equals(type, "attention_required", StringComparison.OrdinalIgnoreCase))
                NotificationRequested?.Invoke(this, (NotificationSoundKind.AttentionRequired, reason));
        }
        catch (JsonException)
        {
            _logHub.Warn($"[{Service.DisplayName}] Ignored malformed browser activity message.");
        }
    }

    internal bool RequestMediaAccess(
        string origin,
        CefMediaAccessPermissionTypes requestedPermissions,
        CefMediaAccessCallback callback)
    {
        Uri? uri = Uri.TryCreate(origin, UriKind.Absolute, out var parsedUri) ? parsedUri : null;
        var allowedTypes = CefMediaAccessPermissionTypes.DeviceAudioCapture |
                           CefMediaAccessPermissionTypes.DeviceVideoCapture;
        if (_disposed ||
            _isAuthPopup ||
            uri is null ||
            !ServicePolicyHelper.IsMediaPermissionAllowed(Service, uri) ||
            requestedPermissions == CefMediaAccessPermissionTypes.None ||
            (requestedPermissions & ~allowedTypes) != CefMediaAccessPermissionTypes.None)
        {
            callback.Cancel();
            ReportStatus($"Denied media access for {uri?.Host ?? "unknown"}.", isWarning: true);
            return true;
        }

        var requested = requestedPermissions & allowedTypes;
        var key = (uri.Host.ToLowerInvariant(), requested);
        if (_mediaPermissions.TryGetValue(key, out var cachedAllowed))
        {
            if (cachedAllowed)
                callback.Continue(requested);
            else
                callback.Cancel();
            return true;
        }

        var labels = new List<string>(2);
        if ((requested & CefMediaAccessPermissionTypes.DeviceVideoCapture) != 0)
            labels.Add("camera");
        if ((requested & CefMediaAccessPermissionTypes.DeviceAudioCapture) != 0)
            labels.Add("microphone");
        NotificationRequested?.Invoke(
            this,
            (NotificationSoundKind.AttentionRequired, $"{Service.DisplayName} requested {string.Join(" and ", labels)} access."));

        Dispatcher.UIThread.Post(async () =>
        {
            var granted = false;
            try
            {
                if (_disposed)
                {
                    callback.Cancel();
                    return;
                }

                var permissionLabel = string.Join(" and ", labels);
                var dialog = new ConfirmDialogWindow(
                    title: $"Allow {string.Join(" and ", labels.Select(label => char.ToUpperInvariant(label[0]) + label[1..]))} Access?",
                    message: $"{Service.DisplayName} ({uri.Host}) is requesting access to your {permissionLabel} for this session.",
                    confirmLabel: "Allow",
                    cancelLabel: "Deny",
                    isDanger: false);
                if (TopLevel.GetTopLevel(this) is Window owner && owner.IsVisible)
                    granted = await dialog.ShowDialog<bool>(owner);
                else
                {
                    var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    dialog.Closed += (_, _) => completion.TrySetResult(dialog.IsConfirmed);
                    dialog.Show();
                    granted = await completion.Task;
                }
            }
            catch (Exception ex)
            {
                _logHub.Warn($"[{Service.DisplayName}] Media permission prompt failed; denied: {ex.Message}");
            }

            _mediaPermissions[key] = granted;
            if (granted && !_disposed)
                callback.Continue(requested);
            else
                callback.Cancel();
            ReportStatus($"User {(granted ? "allowed" : "denied")} {string.Join(" and ", labels)} access for {uri.Host}.");
        });
        return true;
    }

    // Kebijakan fail-closed: tolak semua permission prompt browser-level (termasuk Notifications native Chromium,
    // karena MuGenAI-CEF mengirim Windows Toast sendiri agar tidak muncul notifikasi ganda berlogo Chrome).
    internal bool RequestPermissionPrompt(
        string origin,
        CefPermissionRequestTypes requestedPermissions,
        CefPermissionPromptCallback callback)
    {
        callback.Continue(CefPermissionRequestResult.Deny);

        if (requestedPermissions != CefPermissionRequestTypes.Notifications)
            ReportStatus($"Denied {requestedPermissions} permission for {origin}.", isWarning: true);
        return true;
    }

    internal void OnDownloadStarting(CefDownloadItem downloadItem, string suggestedName, CefBeforeDownloadCallback callback)
    {
        var targetPath = DownloadFileHelper.ReserveUniqueTargetPath(
            _downloadsDirectory,
            suggestedName,
            downloadItem.Url);
        lock (_stateSync)
            _activeDownloadPaths[downloadItem.Id] = targetPath;

        try
        {
            callback.Continue(targetPath, showDialog: false);
        }
        catch
        {
            lock (_stateSync)
                _activeDownloadPaths.Remove(downloadItem.Id);
            DownloadFileHelper.ReleaseReservedTargetPath(targetPath);
            throw;
        }

        ReportStatus($"Downloading {Path.GetFileName(targetPath)}...");
    }

    internal void OnDownloadUpdated(CefDownloadItem downloadItem)
    {
        if (downloadItem.IsComplete)
        {
            ReleaseDownloadReservation(downloadItem.Id, downloadItem.FullPath);
            var fileName = Path.GetFileName(downloadItem.FullPath);
            var message = $"Downloaded {fileName} to data/downloads.";
            _logHub.Info($"[{Service.DisplayName}] {message}");
            DownloadCompleted?.Invoke(this, message);
            NotificationRequested?.Invoke(this, (NotificationSoundKind.TaskCompleted, message));
        }
        else if (downloadItem.IsCanceled)
        {
            ReleaseDownloadReservation(downloadItem.Id, downloadItem.FullPath);
            ReportStatus($"Download interrupted: {downloadItem.SuggestedFileName}", isWarning: true);
        }
    }

    private void ReleaseDownloadReservation(uint downloadId, string? fullPath)
    {
        string? reservedPath = null;
        lock (_stateSync)
        {
            if (_activeDownloadPaths.Remove(downloadId, out var existing))
                reservedPath = existing;
        }

        DownloadFileHelper.ReleaseReservedTargetPath(reservedPath);
        if (!string.IsNullOrWhiteSpace(fullPath))
            DownloadFileHelper.ReleaseReservedTargetPath(fullPath);
    }

    private void ReleaseAllActiveDownloadReservations()
    {
        string[] paths;
        lock (_stateSync)
        {
            if (_activeDownloadPaths.Count == 0)
                return;
            paths = [.. _activeDownloadPaths.Values];
            _activeDownloadPaths.Clear();
        }

        foreach (var path in paths)
            DownloadFileHelper.ReleaseReservedTargetPath(path);
    }

    internal bool TryHandleShortcut(CefKeyEvent keyEvent)
    {
        if (keyEvent.EventType is not (CefKeyEventType.KeyDown or CefKeyEventType.RawKeyDown))
            return false;

        var modifiers = keyEvent.Modifiers;
        if (ShortcutKeyMapper.TryMapCtrlShortcut(
                (uint)keyEvent.WindowsKeyCode,
                (modifiers & CefEventFlags.ControlDown) != 0,
                (modifiers & CefEventFlags.AltDown) != 0,
                (modifiers & CefEventFlags.ShiftDown) != 0,
                out var action))
        {
            Dispatcher.UIThread.Post(() => ShortcutPressed?.Invoke(this, action));
            return true;
        }

        return false;
    }

    private CefBrowser? GetBrowserSnapshot()
    {
        lock (_stateSync)
            return _browser;
    }

    private CefRequestContext CreateRequestContext()
    {
        var settings = new CefRequestContextSettings
        {
            CachePath = _profileDirectory,
            PersistSessionCookies = true
        };
        return CefRequestContext.CreateContext(settings, new BrowserRequestContextHandler());
    }

    private async Task<bool> ResetProfileAsync(bool clearEntireProfile)
    {
        if (!_ownsRequestContext)
            return false;

        await _initializationLock.WaitAsync();
        try
        {
            AuthPopupWindow[] popups;
            lock (_stateSync)
                popups = [.. _authPopups];

            foreach (var popup in popups)
                await popup.CloseBrowserAsync(TimeSpan.FromSeconds(5));

            var browser = GetBrowserSnapshot();
            CefRequestContext? requestContext;
            lock (_stateSync)
                requestContext = _requestContext;

            // Jika browser belum aktif, bersihkan langsung berkas profil di disk.
            if (browser is null || requestContext is null)
            {
                await DeleteProfileDataWithRetryAsync(clearEntireProfile);
                Directory.CreateDirectory(_profileDirectory);
                _mediaPermissions.Clear();
                ReportStatus($"{Service.DisplayName} {(clearEntireProfile ? "session" : "disk cache")} cleared.");
                return true;
            }

            if (clearEntireProfile)
            {
                await ClearSessionInPlaceAsync(browser, requestContext);
                _mediaPermissions.Clear();
                _initialAddress = Service.HomeUrl;
                browser.GetMainFrame().LoadUrl(Service.HomeUrl);
            }
            else
            {
                await ClearCacheInPlaceAsync(browser);
                browser.ReloadIgnoreCache();
            }

            ReportStatus($"{Service.DisplayName} {(clearEntireProfile ? "session" : "disk cache")} cleared.");
            return true;
        }
        catch (Exception ex)
        {
            ReportStatus($"Could not clear {Service.DisplayName} browser data: {ex.Message}", isError: true);
            return false;
        }
        finally
        {
            _initializationLock.Release();
        }
    }

    // Menghapus cookie, cache, dan site storage secara in-place melalui CDP + CefCookieManager
    // tanpa menutup browser/jendela utama (menghindari file lock, WM_CLOSE ke MainWindow, serta
    // menghindari CloseAllConnections/ClearHttpAuthCredentials yang dapat memicu crash di CEF 158).
    private async Task ClearSessionInPlaceAsync(CefBrowser browser, CefRequestContext requestContext)
    {
        var cookiesFlushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var origins = GetOriginsToClear();

        CefRuntime.PostTask(CefThreadId.UI, new CefActionTask(() =>
        {
            try
            {
                var host = browser.GetHost();
                ExecuteDevToolsNoParams(host, "Network.clearBrowserCookies");
                ExecuteDevToolsNoParams(host, "Network.clearBrowserCache");
                ExecuteDevToolsNoParams(host, "Storage.clearCookies");

                foreach (var origin in origins)
                {
                    using var parameters = CefDictionaryValue.Create();
                    parameters.SetString("origin", origin);
                    parameters.SetString("storageTypes", "all");
                    host.ExecuteDevToolsMethod(0, "Storage.clearDataForOrigin", parameters);
                }

                var cookieManager = requestContext.GetCookieManager(null);
                if (cookieManager is null)
                {
                    cookiesFlushed.TrySetResult();
                    return;
                }

                var started = cookieManager.DeleteCookies(
                    string.Empty,
                    string.Empty,
                    new CookieDeleteCallback(_ =>
                    {
                        try
                        {
                            if (!cookieManager.FlushStore(new SimpleCompletionCallback(() => cookiesFlushed.TrySetResult())))
                                cookiesFlushed.TrySetResult();
                        }
                        catch
                        {
                            cookiesFlushed.TrySetResult();
                        }
                    }));

                if (!started)
                    cookiesFlushed.TrySetResult();
            }
            catch (Exception ex)
            {
                cookiesFlushed.TrySetException(ex);
            }
        }));

        try
        {
            await cookiesFlushed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            _logHub.Warn($"[{Service.DisplayName}] Cookie flush timed out during Clear Session; continuing reload.");
        }

        // Beri jeda singkat agar perintah CDP pembersihan storage selesai sebelum memuat ulang halaman utama.
        await Task.Delay(150);
    }

    // Cabut izin Notifications native Chromium pada profil (termasuk yang pernah tersimpan sebelumnya)
    // agar ServiceWorker / Web Notification tidak memunculkan Windows Toast ganda berlogo Chrome.
    private void SuppressNativeChromiumNotifications(CefBrowser browser)
    {
        CefRuntime.PostTask(CefThreadId.UI, new CefActionTask(() =>
        {
            try
            {
                var host = browser.GetHost();
                using var permission = CefDictionaryValue.Create();
                permission.SetString("name", "notifications");

                using var parameters = CefDictionaryValue.Create();
                parameters.SetDictionary("permission", permission);
                parameters.SetString("setting", "denied");

                host.ExecuteDevToolsMethod(0, "Browser.setPermission", parameters);
            }
            catch (Exception ex)
            {
                _logHub.Warn($"[{Service.DisplayName}] Could not suppress native Chromium notifications: {ex.Message}");
            }
        }));
    }

    // Override media feature prefers-reduced-motion melalui CDP Emulation.setEmulatedMedia
    // sehingga animasi Gemini/Muse tetap halus meskipun Windows Animation effects dimatikan.
    private void ApplyMotionEmulation(CefBrowser? browser)
    {
        if (browser is null || _disposed)
            return;

        var modeValue = _reducedMotion
            ? "reduce"
            : (_forceSmoothAnimations ? "no-preference" : null);

        CefRuntime.PostTask(CefThreadId.UI, new CefActionTask(() =>
        {
            if (_disposed)
                return;

            try
            {
                var host = browser.GetHost();
                using var features = CefListValue.Create();
                if (!string.IsNullOrEmpty(modeValue))
                {
                    using var feature = CefDictionaryValue.Create();
                    feature.SetString("name", "prefers-reduced-motion");
                    feature.SetString("value", modeValue);
                    features.SetDictionary(0, feature);
                }

                using var parameters = CefDictionaryValue.Create();
                parameters.SetList("features", features);
                host.ExecuteDevToolsMethod(0, "Emulation.setEmulatedMedia", parameters);
            }
            catch (Exception ex)
            {
                _logHub.Warn($"[{Service.DisplayName}] Could not apply motion emulation: {ex.Message}");
            }
        }));
    }

    private async Task ClearCacheInPlaceAsync(CefBrowser browser)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CefRuntime.PostTask(CefThreadId.UI, new CefActionTask(() =>
        {
            try
            {
                ExecuteDevToolsNoParams(browser.GetHost(), "Network.clearBrowserCache");
            }
            finally
            {
                done.TrySetResult();
            }
        }));

        await done.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(100);
    }

    private static void ExecuteDevToolsNoParams(Xilium.CefGlue.CefBrowserHost host, string method)
    {
        using var emptyParams = CefDictionaryValue.Create();
        host.ExecuteDevToolsMethod(0, method, emptyParams);
    }

    private string[] GetOriginsToClear()
    {
        var origins = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "https://accounts.google.com",
            "https://myaccount.google.com",
            "https://www.google.com",
            "https://google.com"
        };

        if (Uri.TryCreate(Service.HomeUrl, UriKind.Absolute, out var homeUri))
        {
            origins.Add(homeUri.GetLeftPart(UriPartial.Authority));
            if (homeUri.Host.Count(c => c == '.') == 1)
                origins.Add($"{homeUri.Scheme}://www.{homeUri.Host}");
        }

        if (Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var currentUri) &&
            currentUri.Scheme is "http" or "https")
        {
            origins.Add(currentUri.GetLeftPart(UriPartial.Authority));
        }

        return [.. origins];
    }

    private async Task DeleteProfileDataWithRetryAsync(bool clearEntireProfile)
    {
        Exception? lastError = null;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                if (clearEntireProfile)
                {
                    if (Directory.Exists(_profileDirectory))
                        Directory.Delete(_profileDirectory, recursive: true);
                }
                else
                {
                    ClearDiskCacheDirectories(_profileDirectory);
                }
                return;
            }
            catch (IOException ex)
            {
                lastError = ex;
                await Task.Delay(200);
            }
            catch (UnauthorizedAccessException ex)
            {
                lastError = ex;
                await Task.Delay(200);
            }
        }

        if (lastError is not null)
            throw lastError;
    }

    private void CloseBrowser(bool force)
    {
        try
        {
            GetBrowserSnapshot()?.GetHost().CloseBrowser(force);
        }
        catch (Exception ex)
        {
            _logHub.Warn($"[{Service.DisplayName}] Error closing CEF browser: {ex.Message}");
        }
    }

    private void ClearDiskCacheDirectories(string profileDirectory)
    {
        foreach (var relativePath in new[]
                 {
                     "Cache",
                     "Code Cache",
                     "GPUCache",
                     "DawnCache",
                     Path.Combine("Default", "Cache"),
                     Path.Combine("Default", "Code Cache"),
                     Path.Combine("Default", "GPUCache")
                 })
        {
            var path = Path.Combine(profileDirectory, relativePath);
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
    }

    private void ExecuteScript(string script)
    {
        try
        {
            GetBrowserSnapshot()?.GetMainFrame().ExecuteJavaScript(script, CurrentUrl, 1);
        }
        catch (Exception ex)
        {
            _logHub.Warn($"[{Service.DisplayName}] Could not run browser script: {ex.Message}");
        }
    }

    private void UpdateBrowserVisibility()
    {
        try
        {
            var visible = _hostVisible;
            if (_hwnd != IntPtr.Zero)
                NativeWindowHelper.SetChildWindowVisible(_hwnd, visible);

            var host = GetBrowserSnapshot()?.GetHost();
            if (host is null)
                return;

            var browserHwnd = host.GetWindowHandle();
            if (browserHwnd != IntPtr.Zero)
                NativeWindowHelper.SetChildWindowVisible(browserHwnd, visible);

            if (visible)
                RefreshBounds();
        }
        catch (Exception ex)
        {
            _logHub.Warn($"[{Service.DisplayName}] Could not update CEF visibility: {ex.Message}");
        }
    }

    private void OpenAuthPopup(Uri uri)
    {
        CefRequestContext? context;
        lock (_stateSync)
            context = _requestContext;

        if (context is null || _disposed)
            return;

        var popup = new AuthPopupWindow(
            Service,
            context,
            _profileDirectory,
            _downloadsDirectory,
            _logHub,
            _settings,
            uri.AbsoluteUri);
        popup.Closed += (_, _) =>
        {
            lock (_stateSync)
                _authPopups.Remove(popup);
        };
        lock (_stateSync)
            _authPopups.Add(popup);

        if (TopLevel.GetTopLevel(this) is Window owner && owner.IsVisible)
            popup.Show(owner);
        else
            popup.Show();
    }

    private void OpenExternalUri(Uri uri)
    {
        if (uri.Scheme is not ("http" or "https") &&
            !ServicePolicyHelper.IsAllowedExternalUriScheme(uri))
        {
            ReportStatus($"Blocked external URI scheme: {uri.Scheme}.", isWarning: true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            var safeTarget = uri.Scheme is "http" or "https"
                ? $"{uri.Host}{uri.AbsolutePath}"
                : uri.Scheme;
            ReportStatus($"Opened external link ({safeTarget}) in default browser.");
        }
        catch (Exception ex)
        {
            ReportStatus($"Could not open external link: {ex.Message}", isError: true);
        }
    }

    private void ReportStatus(string message, bool isWarning = false, bool isError = false, bool logToHub = true)
    {
        if (logToHub)
        {
            if (isError)
                _logHub.Error($"[{Service.DisplayName}] {message}");
            else if (isWarning)
                _logHub.Warn($"[{Service.DisplayName}] {message}");
            else
                _logHub.Info($"[{Service.DisplayName}] {message}");
        }

        StatusChanged?.Invoke(this, message);
    }

    private sealed class BrowserRequestContextHandler : CefRequestContextHandler
    {
        protected override CefResourceRequestHandler? GetResourceRequestHandler(
            CefBrowser? browser,
            CefFrame? frame,
            CefRequest request,
            bool isNavigation,
            bool isDownload,
            string requestInitiator,
            ref bool disableDefaultHandling) => null;
    }

    private sealed class BrowserClient(CefBrowserHost host) : CefClient
    {
        private readonly CefLifeSpanHandler _lifeSpan = new BrowserLifeSpanHandler(host);
        private readonly CefDisplayHandler _display = new BrowserDisplayHandler(host);
        private readonly CefLoadHandler _load = new BrowserLoadHandler(host);
        private readonly CefRequestHandler _request = new BrowserRequestHandler(host);
        private readonly CefDownloadHandler _download = new BrowserDownloadHandler(host);
        private readonly CefPermissionHandler _permission = new BrowserPermissionHandler(host);
        private readonly CefKeyboardHandler _keyboard = new BrowserKeyboardHandler(host);

        protected override CefLifeSpanHandler GetLifeSpanHandler() => _lifeSpan;
        protected override CefDisplayHandler GetDisplayHandler() => _display;
        protected override CefLoadHandler GetLoadHandler() => _load;
        protected override CefRequestHandler GetRequestHandler() => _request;
        protected override CefDownloadHandler GetDownloadHandler() => _download;
        protected override CefPermissionHandler GetPermissionHandler() => _permission;
        protected override CefKeyboardHandler GetKeyboardHandler() => _keyboard;

        protected override bool OnProcessMessageReceived(
            CefBrowser browser,
            CefFrame frame,
            CefProcessId sourceProcess,
            CefProcessMessage message)
        {
            if (sourceProcess == CefProcessId.Renderer &&
                string.Equals(message.Name, ActivityMessageName, StringComparison.Ordinal))
            {
                host.OnActivityMessage(frame, message);
                return true;
            }

            return false;
        }
    }

    private sealed class BrowserLifeSpanHandler(CefBrowserHost host) : CefLifeSpanHandler
    {
        protected override bool OnBeforePopup(
            CefBrowser browser,
            CefFrame frame,
            int popupId,
            string targetUrl,
            string targetFrameName,
            CefWindowOpenDisposition targetDisposition,
            bool userGesture,
            CefPopupFeatures popupFeatures,
            CefWindowInfo windowInfo,
            ref CefClient client,
            CefBrowserSettings settings,
            ref CefDictionaryValue extraInfo,
            ref bool noJavascriptAccess)
        {
            host.OnPopupRequested(targetUrl, userGesture);
            return true;
        }

        protected override void OnAfterCreated(CefBrowser browser) => host.OnBrowserCreated(browser);

        protected override bool DoClose(CefBrowser browser)
        {
            // Hancurkan hanya child HWND browser CEF agar CEF tidak mengirim WM_CLOSE ke MainWindow
            // dan proses penutupan langsung memicu OnBeforeClose tanpa menunggu timeout.
            var browserHwnd = browser.GetHost().GetWindowHandle();
            if (browserHwnd != IntPtr.Zero)
                NativeWindowHelper.DestroyChildWindow(browserHwnd);
            return true;
        }

        protected override void OnBeforeClose(CefBrowser browser) => host.OnBrowserClosed(browser);
    }

    private sealed class BrowserDisplayHandler(CefBrowserHost host) : CefDisplayHandler
    {
        protected override void OnAddressChange(CefBrowser browser, CefFrame frame, string url) =>
            host.OnAddressChanged(frame, url);
    }

    private sealed class BrowserLoadHandler(CefBrowserHost host) : CefLoadHandler
    {
        protected override void OnLoadStart(CefBrowser browser, CefFrame frame, CefTransitionType transitionType) =>
            host.OnLoadStarted(browser, frame);

        protected override void OnLoadEnd(CefBrowser browser, CefFrame frame, int httpStatusCode) =>
            host.OnLoadCompleted(browser, frame, httpStatusCode);

        protected override void OnLoadError(
            CefBrowser browser,
            CefFrame frame,
            CefErrorCode errorCode,
            string errorText,
            string failedUrl) =>
            host.OnLoadError(frame, errorCode, errorText, failedUrl);
    }

    private sealed class BrowserRequestHandler(CefBrowserHost host) : CefRequestHandler
    {
        protected override bool OnBeforeBrowse(
            CefBrowser browser,
            CefFrame frame,
            CefRequest request,
            bool userGesture,
            bool isRedirect) => host.OnBeforeBrowse(frame, request, userGesture);

        protected override CefResourceRequestHandler? GetResourceRequestHandler(
            CefBrowser? browser,
            CefFrame? frame,
            CefRequest request,
            bool isNavigation,
            bool isDownload,
            string requestInitiator,
            ref bool disableDefaultHandling) => null;

        protected override void OnRenderProcessTerminated(
            CefBrowser browser,
            CefTerminationStatus status,
            int errorCode,
            string error) =>
            host.OnRenderProcessTerminated(status, error);
    }

    private sealed class BrowserDownloadHandler(CefBrowserHost host) : CefDownloadHandler
    {
        protected override bool OnBeforeDownload(
            CefBrowser browser,
            CefDownloadItem downloadItem,
            string suggestedName,
            CefBeforeDownloadCallback callback)
        {
            host.OnDownloadStarting(downloadItem, suggestedName, callback);
            return true;
        }

        protected override void OnDownloadUpdated(
            CefBrowser browser,
            CefDownloadItem downloadItem,
            CefDownloadItemCallback callback) =>
            host.OnDownloadUpdated(downloadItem);
    }

    private sealed class BrowserPermissionHandler(CefBrowserHost host) : CefPermissionHandler
    {
        protected override bool OnRequestMediaAccessPermission(
            CefBrowser browser,
            CefFrame frame,
            string requestingOrigin,
            CefMediaAccessPermissionTypes requestedPermissions,
            CefMediaAccessCallback callback) =>
            host.RequestMediaAccess(requestingOrigin, requestedPermissions, callback);

        protected override bool OnShowPermissionPrompt(
            CefBrowser browser,
            ulong promptId,
            string requestingOrigin,
            CefPermissionRequestTypes requestedPermissions,
            CefPermissionPromptCallback callback) =>
            host.RequestPermissionPrompt(requestingOrigin, requestedPermissions, callback);
    }

    private sealed class BrowserKeyboardHandler(CefBrowserHost host) : CefKeyboardHandler
    {
        protected override bool OnPreKeyEvent(
            CefBrowser browser,
            CefKeyEvent keyEvent,
            IntPtr osEvent,
            out bool isKeyboardShortcut)
        {
            if (host.TryHandleShortcut(keyEvent))
            {
                isKeyboardShortcut = true;
                return true;
            }

            isKeyboardShortcut = false;
            return false;
        }
    }

    private sealed class CefActionTask(Action action) : CefTask
    {
        protected override void Execute() => action();
    }

    private sealed class CookieDeleteCallback(Action<int> onComplete) : CefDeleteCookiesCallback
    {
        protected override void OnComplete(int numDeleted) => onComplete(numDeleted);
    }

    private sealed class SimpleCompletionCallback(Action onComplete) : CefCompletionCallback
    {
        protected override void OnComplete() => onComplete();
    }
}
