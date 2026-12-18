using System.Runtime.InteropServices;
using Avalonia.Controls;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Assigns a distinct Windows Taskbar AppUserModelID and relaunch metadata per window
// (Launcher, Single Profile, or Split Workspace) so each account gets its own unstacked taskbar button and icon.
public static class TaskbarIdentityService
{
    private static readonly Guid PropertyStoreIid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid AppUserModelFmtId = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    private static readonly PropertyKey PKeyAppUserModelId = new(AppUserModelFmtId, 5);
    private static readonly PropertyKey PKeyRelaunchCommand = new(AppUserModelFmtId, 2);
    private static readonly PropertyKey PKeyRelaunchIconResource = new(AppUserModelFmtId, 3);
    private static readonly PropertyKey PKeyRelaunchDisplayName = new(AppUserModelFmtId, 4);

    public static void ApplyLauncherIdentity(Window window, LogHub? logHub = null)
    {
        var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero)
            return;

        var exePath = ResolvePortableExePath();
        var relaunchCmd = TaskbarIdentityHelper.BuildRelaunchCommand(exePath, "--launcher");
        var iconResource = string.IsNullOrEmpty(exePath) ? null : $"{exePath},0";

        ApplyWindowProperties(
            hwnd,
            TaskbarIdentityHelper.LauncherAppId,
            displayName: "MuGenAI-CEF Launcher",
            relaunchCommand: relaunchCmd,
            iconResource: iconResource,
            logHub: logHub);
    }

    public static void ApplyWorkspaceIdentity(
        Window window,
        PortablePaths paths,
        ProfileStore profileStore,
        AccountProfile primary,
        AccountProfile? secondary,
        LogHub? logHub = null)
    {
        try
        {
            window.Icon = ProfileIconGenerator.CreateWindowIcon(primary, secondary);
        }
        catch (Exception ex)
        {
            logHub?.Warn($"Could not generate taskbar icon for '{primary.DisplayTitle}': {ex.Message}");
        }

        string? icoPath = null;
        try
        {
            icoPath = secondary is null
                ? Path.Combine(profileStore.GetProfileDirectoryPath(primary), "taskbar.ico")
                : Path.Combine(paths.DataDirectory, "icons", TaskbarIdentityHelper.BuildSplitIconFileName(primary.Id, secondary.Id));

            if (!ProfileIconGenerator.TryWriteIcoFile(icoPath, primary, secondary))
                icoPath = null;
        }
        catch (Exception ex)
        {
            logHub?.Warn($"Could not write taskbar .ico file: {ex.Message}");
            icoPath = null;
        }

        var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero)
            return;

        var appId = secondary is null
            ? TaskbarIdentityHelper.BuildProfileAppId(primary.Id)
            : TaskbarIdentityHelper.BuildSplitAppId(primary.Id, secondary.Id);

        var exePath = ResolvePortableExePath();
        var relaunchArgs = secondary is null
            ? $"--profile {primary.Id}"
            : $"--split={primary.Id},{secondary.Id}";
        var relaunchCmd = TaskbarIdentityHelper.BuildRelaunchCommand(exePath, relaunchArgs);
        var displayName = TaskbarIdentityHelper.BuildWorkspaceDisplayName(primary, secondary);

        ApplyWindowProperties(
            hwnd,
            appId,
            displayName: displayName,
            relaunchCommand: relaunchCmd,
            iconResource: icoPath,
            logHub: logHub);
    }

    private static void ApplyWindowProperties(
        IntPtr hwnd,
        string appId,
        string displayName,
        string? relaunchCommand,
        string? iconResource,
        LogHub? logHub)
    {
        if (!OperatingSystem.IsWindows())
            return;

        IPropertyStore? store = null;
        try
        {
            var iid = PropertyStoreIid;
            var hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store is null)
                return;

            SetStringProperty(store, PKeyAppUserModelId, appId);
            SetStringProperty(store, PKeyRelaunchDisplayName, displayName);

            if (!string.IsNullOrWhiteSpace(relaunchCommand))
                SetStringProperty(store, PKeyRelaunchCommand, relaunchCommand);

            if (!string.IsNullOrWhiteSpace(iconResource))
                SetStringProperty(store, PKeyRelaunchIconResource, iconResource);

            store.Commit();
        }
        catch (Exception ex)
        {
            logHub?.Warn($"Could not apply taskbar identity '{appId}': {ex.Message}");
        }
        finally
        {
            if (store is not null)
                Marshal.ReleaseComObject(store);
        }
    }

    private static void SetStringProperty(IPropertyStore store, PropertyKey key, string value)
    {
        var pv = PropVariant.FromString(value);
        try
        {
            store.SetValue(ref key, ref pv);
        }
        finally
        {
            PropVariantClear(ref pv);
        }
    }

    private static string? ResolvePortableExePath()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) ||
            !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(exePath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return exePath;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        private const ushort VtLpwstr = 31;

        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(2)] public ushort Reserved1;
        [FieldOffset(4)] public ushort Reserved2;
        [FieldOffset(6)] public ushort Reserved3;
        [FieldOffset(8)] public IntPtr PointerValue;
        [FieldOffset(16)] public IntPtr Padding;

        public static PropVariant FromString(string value) => new()
        {
            Vt = VtLpwstr,
            PointerValue = Marshal.StringToCoTaskMemUni(value)
        };
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint propertyCount);
        int GetAt(uint propertyIndex, out PropertyKey key);
        int GetValue(ref PropertyKey key, out PropVariant value);
        int SetValue(ref PropertyKey key, ref PropVariant value);
        int Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(
        IntPtr hwnd,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? propertyStore);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);
}
