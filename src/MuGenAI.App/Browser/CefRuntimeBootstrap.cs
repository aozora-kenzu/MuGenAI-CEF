using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;
using Xilium.CefGlue;

namespace MuGenAI.App.Browser;

// Mengelola inisialisasi subprocess dan browser-process Chromium Embedded Framework (CEF) secara on-demand dari data/cef/.
internal static class CefRuntimeBootstrap
{
    private static readonly object SyncRoot = new();
    private static readonly CefColor GitHubDarkColor = new(255, 13, 17, 23);
    private static MuGenAICefApp? _application;
    private static bool _initialized;
    private static int _activeBrowserCount;

    public static bool IsInitialized => _initialized;
    public static int ActiveBrowserCount => Math.Max(0, Volatile.Read(ref _activeBrowserCount));

    internal static void RegisterActiveBrowser() => Interlocked.Increment(ref _activeBrowserCount);

    internal static void UnregisterActiveBrowser()
    {
        while (true)
        {
            var current = Volatile.Read(ref _activeBrowserCount);
            if (current <= 0)
                return;
            if (Interlocked.CompareExchange(ref _activeBrowserCount, current - 1, current) == current)
                return;
        }
    }

    public static bool TryExecuteSubprocess(string[] args, out int exitCode)
    {
        if (!args.Any(static arg => arg.StartsWith("--type=", StringComparison.Ordinal)))
        {
            exitCode = 0;
            return false;
        }

        try
        {
            var paths = new PortablePaths();
            var cefDir = paths.CefDirectory;
            NativeWindowHelper.SetNativeDllSearchDirectory(cefDir);
            CefRuntime.Load(cefDir);

            var application = new MuGenAICefApp();
            exitCode = CefRuntime.ExecuteProcess(
                new CefMainArgs(Environment.GetCommandLineArgs()),
                application,
                IntPtr.Zero);
            return true;
        }
        catch
        {
            exitCode = -1;
            return true;
        }
    }

    public static void Initialize(PortablePaths paths, AppSettings settings)
    {
        lock (SyncRoot)
        {
            if (_initialized)
                return;

            var cefDir = paths.CefDirectory;
            var validation = CefRuntimeFileValidator.ValidateDirectory(cefDir, requireVersionMatch: true);
            if (!validation.IsValid)
                throw new FileNotFoundException(validation.BuildErrorMessage(cefDir));

            var processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
                throw new InvalidOperationException("Could not resolve MuGenAI-CEF executable path for CEF subprocesses.");

            var sharedCachePath = Path.Combine(paths.ProfilesDirectory, "_shared");
            Directory.CreateDirectory(paths.ProfilesDirectory);
            Directory.CreateDirectory(sharedCachePath);
            Directory.CreateDirectory(paths.LogsDirectory);

            var app = new MuGenAICefApp(settings);
            try
            {
                NativeWindowHelper.SetNativeDllSearchDirectory(cefDir);
                CefRuntime.Load(cefDir);

                var cefSettings = new CefSettings
                {
                    RootCachePath = paths.ProfilesDirectory,
                    CachePath = sharedCachePath,
                    ResourcesDirPath = cefDir,
                    LocalesDirPath = Path.Combine(cefDir, "locales"),
                    LogFile = Path.Combine(paths.LogsDirectory, "cef.log"),
                    LogSeverity = CefLogSeverity.Warning,
                    MultiThreadedMessageLoop = true,
                    // Managed .NET host does not link native cef_sandbox.lib; sandboxInfo is IntPtr.Zero.
                    NoSandbox = true,
                    BackgroundColor = GitHubDarkColor,
                    BrowserSubprocessPath = processPath
                };

                CefRuntime.Initialize(
                    new CefMainArgs(Environment.GetCommandLineArgs()),
                    cefSettings,
                    app,
                    IntPtr.Zero);

                _application = app;
                _initialized = true;
            }
            catch
            {
                _application = null;
                _initialized = false;
                throw;
            }
        }
    }

    public static void Shutdown()
    {
        lock (SyncRoot)
        {
            if (!_initialized)
                return;

            try
            {
                CefRuntime.Shutdown(skipGC: false);
            }
            finally
            {
                _application = null;
                _initialized = false;
                Volatile.Write(ref _activeBrowserCount, 0);
            }
        }
    }
}

internal sealed class MuGenAICefApp : CefApp
{
    private readonly AppSettings? _settings;
    private readonly CefBrowserProcessHandler _browserProcessHandler = new MuGenAIBrowserProcessHandler();
    private readonly CefRenderProcessHandler _renderProcessHandler = new ActivityRenderProcessHandler();

    public MuGenAICefApp(AppSettings? settings = null)
    {
        _settings = settings;
    }

    protected override CefBrowserProcessHandler GetBrowserProcessHandler() => _browserProcessHandler;

    protected override CefRenderProcessHandler GetRenderProcessHandler() => _renderProcessHandler;

    protected override void OnBeforeCommandLineProcessing(string processType, CefCommandLine commandLine)
    {
        if (!string.IsNullOrEmpty(processType))
            return;

        foreach (var entry in CefCommandLineOptions.GetSwitchEntries(_settings ?? new AppSettings()))
        {
            if (string.IsNullOrEmpty(entry.Value))
            {
                commandLine.AppendSwitch(entry.Name);
            }
            else if (entry.Name.Equals("disable-features", StringComparison.OrdinalIgnoreCase) &&
                     commandLine.HasSwitch(entry.Name))
            {
                var existing = commandLine.GetSwitchValue(entry.Name);
                var merged = string.IsNullOrWhiteSpace(existing)
                    ? entry.Value
                    : string.Join(",", existing
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Concat(entry.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        .Distinct(StringComparer.OrdinalIgnoreCase));
                commandLine.AppendSwitch(entry.Name, merged);
            }
            else
            {
                commandLine.AppendSwitch(entry.Name, entry.Value);
            }
        }
    }
}

internal sealed class MuGenAIBrowserProcessHandler : CefBrowserProcessHandler
{
    protected override void OnContextInitialized()
    {
    }
}

internal sealed class ActivityRenderProcessHandler : CefRenderProcessHandler
{
    private const string MessageName = "MuGenAI.Activity";

    protected override void OnContextCreated(CefBrowser browser, CefFrame frame, CefV8Context context)
    {
        if (!frame.IsMain || !context.Enter())
            return;

        try
        {
            var bridge = CefV8Value.CreateObject(null, null);
            bridge.SetValue(
                "postMessage",
                CefV8Value.CreateFunction("postMessage", new ActivityMessageHandler(frame)),
                CefV8PropertyAttribute.ReadOnly | CefV8PropertyAttribute.DontDelete);
            context.GetGlobal().SetValue(
                "__mugenaiNative",
                bridge,
                CefV8PropertyAttribute.ReadOnly | CefV8PropertyAttribute.DontDelete);
        }
        finally
        {
            context.Exit();
        }
    }

    private sealed class ActivityMessageHandler(CefFrame frame) : CefV8Handler
    {
        protected override bool Execute(
            string name,
            CefV8Value obj,
            CefV8Value[] arguments,
            out CefV8Value returnValue,
            out string exception)
        {
            returnValue = CefV8Value.CreateNull();
            exception = string.Empty;
            if (!string.Equals(name, "postMessage", StringComparison.Ordinal) ||
                arguments.Length != 1 ||
                arguments[0] is not { IsString: true } argument)
            {
                exception = "Invalid activity message.";
                return true;
            }

            using var message = CefProcessMessage.Create(MessageName);
            var messageArguments = message.Arguments;
            if (messageArguments is null)
            {
                exception = "Could not create activity message arguments.";
                return true;
            }

            messageArguments.SetSize(1);
            messageArguments.SetString(0, argument.GetStringValue());
            frame.SendProcessMessage(CefProcessId.Browser, message);
            returnValue = CefV8Value.CreateBool(true);
            return true;
        }
    }
}
