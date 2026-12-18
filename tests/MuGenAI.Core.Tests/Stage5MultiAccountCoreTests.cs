using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.Core.Tests;

public sealed class Stage5MultiAccountCoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "MuGenAI_Stage5_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ProfileStore_MigratesLegacyMuseAndGeminiProfilesAndInheritsZoom()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();

        // Simulate existing v1.0.0 session files under data/profiles/muse and data/profiles/gemini.
        var legacyMuseMarker = Path.Combine(paths.MuseProfileDirectory, "legacy-session.dat");
        var legacyGeminiMarker = Path.Combine(paths.GeminiProfileDirectory, "legacy-session.dat");
        File.WriteAllText(legacyMuseMarker, "muse-v1");
        File.WriteAllText(legacyGeminiMarker, "gemini-v1");

        var legacySettings = new AppSettings
        {
            ZoomMuse = 1.25,
            ZoomGemini = 0.9
        };

        var store = new ProfileStore(paths);
        var migrated = store.LoadOrMigrate(legacySettings);

        Assert.True(File.Exists(paths.ProfilesFilePath));
        Assert.Equal(2, migrated.Count);

        var muse = Assert.Single(migrated, p => p.ServiceId == ServiceId.Muse);
        Assert.Equal(ProfileStore.DefaultMuseProfileId, muse.Id);
        Assert.Equal("Default", muse.Name);
        Assert.Equal("muse", muse.FolderName);
        Assert.Equal(1.25, muse.ZoomFactor);
        Assert.True(muse.IsDefault);
        Assert.True(File.Exists(Path.Combine(store.GetProfileDirectoryPath(muse), "legacy-session.dat")));

        var gemini = Assert.Single(migrated, p => p.ServiceId == ServiceId.Gemini);
        Assert.Equal(ProfileStore.DefaultGeminiProfileId, gemini.Id);
        Assert.Equal("Default", gemini.Name);
        Assert.Equal("gemini", gemini.FolderName);
        Assert.Equal(0.9, gemini.ZoomFactor);
        Assert.True(gemini.IsDefault);
        Assert.True(File.Exists(Path.Combine(store.GetProfileDirectoryPath(gemini), "legacy-session.dat")));
    }

    [Fact]
    public void ProfileStore_CreatesRenamesUpdatesZoomAndPersistsMultiAccountProfiles()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();
        var store = new ProfileStore(paths);
        store.LoadOrMigrate();

        var workGemini = store.CreateProfile(ServiceId.Gemini, "  Work   Account  ", "#3fb950");
        var studioMuse = store.CreateProfile(ServiceId.Muse, "Studio", "invalid-color");

        Assert.Equal("Work Account", workGemini.Name);
        Assert.Equal("#3fb950", workGemini.AccentColor);
        Assert.StartsWith("gemini-work-account-", workGemini.Id, StringComparison.Ordinal);
        Assert.True(Directory.Exists(store.GetProfileDirectoryPath(workGemini)));

        Assert.Equal("Studio", studioMuse.Name);
        Assert.Equal(ProfileColorPalette.DefaultMuseColor, studioMuse.AccentColor);
        Assert.True(Directory.Exists(store.GetProfileDirectoryPath(studioMuse)));

        var renamed = store.RenameProfile(workGemini.Id, "Gemini Kerja", "#d29922");
        Assert.Equal("Gemini Kerja", renamed.Name);
        Assert.Equal("#d29922", renamed.AccentColor);
        Assert.Equal(workGemini.FolderName, renamed.FolderName); // Folder must remain stable for CEF sessions.

        Assert.True(store.UpdateZoom(workGemini.Id, 2.5)); // Clamped to 2.0
        var usedAt = new DateTimeOffset(2026, 12, 18, 1, 30, 0, TimeSpan.Zero);
        Assert.True(store.MarkUsed(workGemini.Id, usedAt));

        // Reload from disk with a fresh store instance to verify atomic persistence.
        var reloadedStore = new ProfileStore(paths);
        var all = reloadedStore.LoadOrMigrate();
        Assert.Equal(4, all.Count);

        var reloadedWork = reloadedStore.FindById(workGemini.Id);
        Assert.NotNull(reloadedWork);
        Assert.Equal("Gemini Kerja", reloadedWork!.Name);
        Assert.Equal("#d29922", reloadedWork.AccentColor);
        Assert.Equal(2.0, reloadedWork.ZoomFactor);
        Assert.Equal(usedAt, reloadedWork.LastUsedUtc);
        Assert.Equal(2, reloadedStore.GetByService(ServiceId.Gemini).Count);
        Assert.Equal(2, reloadedStore.GetByService(ServiceId.Muse).Count);
    }

    [Fact]
    public void ProfileStore_DeleteBlocksRunningOrLastRemainingProfileAndCleansFolder()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();
        var store = new ProfileStore(paths);
        store.LoadOrMigrate();

        var extra = store.CreateProfile(ServiceId.Gemini, "Temporary");
        var extraDir = store.GetProfileDirectoryPath(extra);
        File.WriteAllText(Path.Combine(extraDir, "cache.bin"), "data");

        // Running profile cannot be deleted.
        var runningResult = store.DeleteProfile(extra.Id, isCurrentlyRunning: true);
        Assert.False(runningResult.Success);
        Assert.True(Directory.Exists(extraDir));

        // Stopped profile is deleted along with its folder.
        var deletedResult = store.DeleteProfile(extra.Id, isCurrentlyRunning: false);
        Assert.True(deletedResult.Success);
        Assert.True(deletedResult.FolderDeleted);
        Assert.False(Directory.Exists(extraDir));
        Assert.Null(store.FindById(extra.Id));

        // Can delete down to 1 profile, then deleting the last profile is blocked.
        var deleteDefaultGemini = store.DeleteProfile(ProfileStore.DefaultGeminiProfileId, isCurrentlyRunning: false);
        Assert.True(deleteDefaultGemini.Success);
        var deleteLast = store.DeleteProfile(ProfileStore.DefaultMuseProfileId, isCurrentlyRunning: false);
        Assert.False(deleteLast.Success);
        Assert.Single(store.GetAll());
    }

    [Fact]
    public void ProfileStore_RecoversFromCorruptJsonAndRejectsUnsafeFolderNames()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();

        // Corrupt JSON triggers backup + fallback to default migrated profiles.
        File.WriteAllText(paths.ProfilesFilePath, "{ broken json");
        var store = new ProfileStore(paths);
        var recovered = store.LoadOrMigrate();
        Assert.Equal(2, recovered.Count);
        Assert.Contains(Directory.GetFiles(paths.DataDirectory), f => Path.GetFileName(f).StartsWith("profiles.json.corrupt.", StringComparison.Ordinal));

        // Unsafe / traversal / _shared folder names must be stripped on load.
        var poisonedJson = """
        {
          "SchemaVersion": 1,
          "Profiles": [
            { "Id": "evil1", "Name": "Evil", "ServiceId": "Gemini", "FolderName": "../outside", "AccentColor": "#58a6ff", "ZoomFactor": 1.0 },
            { "Id": "evil2", "Name": "Shared", "ServiceId": "Gemini", "FolderName": "_shared", "AccentColor": "#58a6ff", "ZoomFactor": 1.0 },
            { "Id": "valid1", "Name": "Valid", "ServiceId": "Gemini", "FolderName": "gemini-valid", "AccentColor": "#3fb950", "ZoomFactor": 1.1 }
          ]
        }
        """;
        File.WriteAllText(paths.ProfilesFilePath, poisonedJson);

        var strictStore = new ProfileStore(paths);
        var sanitized = strictStore.LoadOrMigrate();
        var onlyValid = Assert.Single(sanitized);
        Assert.Equal("valid1", onlyValid.Id);
        Assert.Equal("gemini-valid", onlyValid.FolderName);
    }

    [Fact]
    public void PortablePaths_TryResolveProfileDirectory_BlocksTraversalAndReservedNames()
    {
        var paths = new PortablePaths(_tempRoot);

        Assert.True(paths.TryResolveProfileDirectory("gemini-work-1234", out var validPath));
        Assert.StartsWith(paths.ProfilesDirectory, validPath, StringComparison.OrdinalIgnoreCase);

        Assert.False(paths.TryResolveProfileDirectory("_shared", out _));
        Assert.False(paths.TryResolveProfileDirectory("..", out _));
        Assert.False(paths.TryResolveProfileDirectory("../settings.json", out _));
        Assert.False(paths.TryResolveProfileDirectory("nested\\sub", out _));
        Assert.False(paths.TryResolveProfileDirectory("nested/sub", out _));
        Assert.False(paths.TryResolveProfileDirectory(@"C:\Windows", out _));
        Assert.Throws<ArgumentException>(() => paths.GetProfileDirectory("../escape"));
    }

    [Fact]
    public void LaunchArgumentParser_ParsesCliAndIpcPayloadsSafely()
    {
        var launcher = LaunchArgumentParser.ParseCommandLine(["--launcher"]);
        Assert.Equal(LaunchRequestKind.Launcher, launcher.Kind);
        Assert.Equal("LAUNCHER", LaunchArgumentParser.SerializeIpcCommand(launcher));

        var single = LaunchArgumentParser.ParseCommandLine(["--profile", "gemini-work-12ab"]);
        Assert.Equal(LaunchRequestKind.SingleProfile, single.Kind);
        Assert.Equal("gemini-work-12ab", single.PrimaryProfileId);
        var singleIpc = LaunchArgumentParser.SerializeIpcCommand(single);
        Assert.Equal("PROFILE:gemini-work-12ab", singleIpc);
        Assert.Equal(single, LaunchArgumentParser.ParseIpcCommand(singleIpc));

        var split = LaunchArgumentParser.ParseCommandLine(["--split=muse-default,gemini-work-12ab"]);
        Assert.Equal(LaunchRequestKind.SplitProfiles, split.Kind);
        Assert.Equal("muse-default", split.PrimaryProfileId);
        Assert.Equal("gemini-work-12ab", split.SecondaryProfileId);
        var splitIpc = LaunchArgumentParser.SerializeIpcCommand(split);
        Assert.Equal("SPLIT:muse-default:gemini-work-12ab", splitIpc);
        Assert.Equal(split, LaunchArgumentParser.ParseIpcCommand(splitIpc));

        // Duplicate split profile or unsafe characters fall back safely to Default.
        Assert.Equal(LaunchRequestKind.Default, LaunchArgumentParser.ParseCommandLine(["--split=muse-default,muse-default"]).Kind);
        Assert.Equal(LaunchRequestKind.Default, LaunchArgumentParser.ParseCommandLine(["--profile=../evil"]).Kind);
        Assert.Equal(LaunchRequestKind.Default, LaunchArgumentParser.ParseIpcCommand("PROFILE:../evil").Kind);
    }

    [Fact]
    public void ProfileStore_DeleteRemovesReadOnlyNestedFilesImmediately()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();
        var store = new ProfileStore(paths);
        store.LoadOrMigrate();

        var profile = store.CreateProfile(ServiceId.Gemini, "ReadOnlyTest");
        var dir = store.GetProfileDirectoryPath(profile);
        var nestedDir = Path.Combine(dir, "Network", "Cache");
        Directory.CreateDirectory(nestedDir);

        var readOnlyFile = Path.Combine(nestedDir, "Cookies");
        File.WriteAllText(readOnlyFile, "cookie-bytes");
        File.SetAttributes(readOnlyFile, FileAttributes.ReadOnly);

        var result = store.DeleteProfile(profile.Id, isCurrentlyRunning: false, deleteProfileFolder: true);

        Assert.True(result.Success);
        Assert.True(result.FolderDeleted);
        Assert.False(result.PendingCleanupOnExit);
        Assert.False(Directory.Exists(dir));
        Assert.Empty(store.GetPendingDeletedFolders());
    }

    [Fact]
    public void ProfileStore_DeleteDefersLockedFolderAndPurgesAfterUnlock()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();
        var store = new ProfileStore(paths);
        store.LoadOrMigrate();

        var profile = store.CreateProfile(ServiceId.Gemini, "LockedCefProfile");
        var dir = store.GetProfileDirectoryPath(profile);
        var unlockedFile = Path.Combine(dir, "Preferences");
        var lockFile = Path.Combine(dir, "LOCK");
        File.WriteAllText(unlockedFile, "{}");
        File.WriteAllText(lockFile, "lock");

        // Hold an exclusive lock on LOCK (simulating active CEF NetworkService/BrowserContext handle).
        using (var lockHandle = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = store.DeleteProfile(profile.Id, isCurrentlyRunning: false, deleteProfileFolder: true);

            Assert.True(result.Success);
            Assert.False(result.FolderDeleted);
            Assert.True(result.PendingCleanupOnExit);
            Assert.Null(store.FindById(profile.Id));
            // Unlocked sibling files should already be swept immediately.
            Assert.False(File.Exists(unlockedFile));
            Assert.True(Directory.Exists(dir));
            Assert.Contains(profile.FolderName, store.GetPendingDeletedFolders());
        }

        // Simulate next startup or post-CefRuntime.Shutdown() purge after lock is released.
        var reloadedStore = new ProfileStore(paths);
        reloadedStore.LoadOrMigrate();
        var purged = reloadedStore.PurgePendingDeletedFolders();

        Assert.Contains(profile.FolderName, purged);
        Assert.False(Directory.Exists(dir));
        Assert.Empty(reloadedStore.GetPendingDeletedFolders());
    }

    [Fact]
    public void PortablePaths_EnsureDirectories_DoesNotRecreateDeletedDefaultFoldersAfterMigration()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();
        var store = new ProfileStore(paths);
        store.LoadOrMigrate();

        // Delete default Gemini profile (and its folder).
        var deleted = store.DeleteProfile(ProfileStore.DefaultGeminiProfileId, isCurrentlyRunning: false, deleteProfileFolder: true);
        Assert.True(deleted.Success);
        Assert.True(deleted.FolderDeleted);
        Assert.False(Directory.Exists(paths.GeminiProfileDirectory));

        // Subsequent app startup calling EnsureDirectories() must NOT recreate data/profiles/gemini.
        paths.EnsureDirectories();
        Assert.False(Directory.Exists(paths.GeminiProfileDirectory));
    }

    [Fact]
    public void ProfileStore_MoveProfileReordersPersistsAndIgnoresNoOps()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();
        var store = new ProfileStore(paths);
        store.LoadOrMigrate();

        var work = store.CreateProfile(ServiceId.Gemini, "Work");
        var studio = store.CreateProfile(ServiceId.Muse, "Studio");
        // Initial order: [muse-default, gemini-default, work, studio]

        // No-op moves should return false without altering order.
        Assert.False(store.MoveProfile(ProfileStore.DefaultMuseProfileId, ProfileStore.DefaultMuseProfileId, false));
        Assert.False(store.MoveProfile(ProfileStore.DefaultMuseProfileId, ProfileStore.DefaultGeminiProfileId, insertAfter: false));
        Assert.False(store.MoveProfile(ProfileStore.DefaultGeminiProfileId, ProfileStore.DefaultMuseProfileId, insertAfter: true));
        Assert.False(store.MoveProfile("unknown-id", work.Id, false));

        // Move "studio" before "muse-default" -> [studio, muse-default, gemini-default, work]
        Assert.True(store.MoveProfile(studio.Id, ProfileStore.DefaultMuseProfileId, insertAfter: false));
        Assert.Equal(
            [studio.Id, ProfileStore.DefaultMuseProfileId, ProfileStore.DefaultGeminiProfileId, work.Id],
            store.GetAll().Select(p => p.Id).ToArray());

        // Move "muse-default" after "work" -> [studio, gemini-default, work, muse-default]
        Assert.True(store.MoveProfile(ProfileStore.DefaultMuseProfileId, work.Id, insertAfter: true));

        // Reload from disk to verify persisted order.
        var reloaded = new ProfileStore(paths);
        reloaded.LoadOrMigrate();
        Assert.Equal(
            [studio.Id, ProfileStore.DefaultGeminiProfileId, work.Id, ProfileStore.DefaultMuseProfileId],
            reloaded.GetAll().Select(p => p.Id).ToArray());
    }

    [Fact]
    public void TaskbarIdentityHelper_BuildsDistinctSafeAppIdsAndRelaunchCommands()
    {
        var singleId = TaskbarIdentityHelper.BuildProfileAppId("gemini-work-a1b2c3");
        Assert.Equal("AKZTeam.MuGenAI-CEF.Profile.gemini-work-a1b2c3", singleId);
        Assert.NotEqual(TaskbarIdentityHelper.LauncherAppId, singleId);

        var splitId = TaskbarIdentityHelper.BuildSplitAppId("muse-default", "gemini-default");
        Assert.Equal("AKZTeam.MuGenAI-CEF.Split.muse-default.gemini-default", splitId);
        Assert.NotEqual(singleId, splitId);

        // Very long profile IDs must be bounded under Windows' 128-char AppUserModelID limit.
        var longId = new string('x', 150);
        var boundedSingle = TaskbarIdentityHelper.BuildProfileAppId(longId);
        var boundedSplit = TaskbarIdentityHelper.BuildSplitAppId(longId, longId);
        Assert.True(boundedSingle.Length <= 120);
        Assert.True(boundedSplit.Length <= 120);

        Assert.Equal("\"C:\\Apps\\MuGenAI-CEF.exe\" --profile gemini-default",
            TaskbarIdentityHelper.BuildRelaunchCommand(@"C:\Apps\MuGenAI-CEF.exe", "--profile gemini-default"));
        Assert.Equal(string.Empty, TaskbarIdentityHelper.BuildRelaunchCommand(null, "--launcher"));

        var splitIconName = TaskbarIdentityHelper.BuildSplitIconFileName("muse-default", "gemini-default");
        Assert.StartsWith("split-", splitIconName, StringComparison.Ordinal);
        Assert.EndsWith(".ico", splitIconName, StringComparison.Ordinal);
    }

    [Fact]
    public void TaskbarIdentityHelper_BuildsCacheBustingToastLogoFileNames()
    {
        Assert.Equal("toast-gemini-3fb950.png",
            TaskbarIdentityHelper.BuildToastLogoFileName(ServiceId.Gemini, "#3FB950"));
        Assert.Equal("toast-muse-58a6ff.png",
            TaskbarIdentityHelper.BuildToastLogoFileName(ServiceId.Muse, "not-a-color"));

        var profile = new AccountProfile
        {
            Id = "gemini-work",
            Name = "Work",
            ServiceId = ServiceId.Gemini,
            FolderName = "gemini-work",
            AccentColor = "#f778ba"
        };
        var beforeEdit = TaskbarIdentityHelper.BuildToastLogoFileName(profile);
        Assert.Equal("toast-gemini-f778ba.png", beforeEdit);

        profile.AccentColor = "#d29922";
        var afterEdit = TaskbarIdentityHelper.BuildToastLogoFileName(profile);
        Assert.Equal("toast-gemini-d29922.png", afterEdit);
        Assert.NotEqual(beforeEdit, afterEdit);
    }

    [Fact]
    public void TaskbarIdentityHelper_EvaluatesPerWindowBackgroundStateAcrossSameProcessWindows()
    {
        const uint appPid = 4200;
        const uint geminiChildPid = 8801;
        const uint museChildPid = 8802;
        const nint geminiHwnd = 1001;
        const nint museHwnd = 1002;
        const nint externalHwnd = 9999;

        bool IsGeminiChild(uint pid) => pid == geminiChildPid;

        // 1. Gemini window itself is in the foreground -> NOT background.
        Assert.False(TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: true, isMinimized: false,
            targetHwnd: geminiHwnd, foregroundHwnd: geminiHwnd,
            foregroundRootHwnd: geminiHwnd, foregroundRootOwnerHwnd: geminiHwnd,
            foregroundProcessId: appPid, currentProcessId: appPid,
            isWindowOwnedProcess: IsGeminiChild));

        // 2. Modal dialog owned by Gemini is in the foreground -> NOT background.
        Assert.False(TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: true, isMinimized: false,
            targetHwnd: geminiHwnd, foregroundHwnd: 5555,
            foregroundRootHwnd: 5555, foregroundRootOwnerHwnd: geminiHwnd,
            foregroundProcessId: appPid, currentProcessId: appPid,
            isWindowOwnedProcess: IsGeminiChild));

        // 3. Another MuGenAI-CEF window (Muse or Launcher) in the SAME process is in foreground -> Gemini IS background!
        Assert.True(TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: true, isMinimized: false,
            targetHwnd: geminiHwnd, foregroundHwnd: museHwnd,
            foregroundRootHwnd: museHwnd, foregroundRootOwnerHwnd: museHwnd,
            foregroundProcessId: appPid, currentProcessId: appPid,
            isWindowOwnedProcess: IsGeminiChild));

        // 4. Detached child window owned by THIS Gemini window -> NOT background.
        Assert.False(TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: true, isMinimized: false,
            targetHwnd: geminiHwnd, foregroundHwnd: 7777,
            foregroundRootHwnd: 7777, foregroundRootOwnerHwnd: 7777,
            foregroundProcessId: geminiChildPid, currentProcessId: appPid,
            isWindowOwnedProcess: IsGeminiChild));

        // 5. Detached child window owned by ANOTHER workspace (Muse) -> Gemini IS background.
        Assert.True(TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: true, isMinimized: false,
            targetHwnd: geminiHwnd, foregroundHwnd: 7778,
            foregroundRootHwnd: 7778, foregroundRootOwnerHwnd: 7778,
            foregroundProcessId: museChildPid, currentProcessId: appPid,
            isWindowOwnedProcess: IsGeminiChild));

        // 6. External app window or minimized/hidden -> IS background.
        Assert.True(TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: true, isMinimized: false,
            targetHwnd: geminiHwnd, foregroundHwnd: externalHwnd,
            foregroundRootHwnd: externalHwnd, foregroundRootOwnerHwnd: externalHwnd,
            foregroundProcessId: 9000, currentProcessId: appPid,
            isWindowOwnedProcess: IsGeminiChild));

        Assert.True(TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: true, isMinimized: true,
            targetHwnd: geminiHwnd, foregroundHwnd: geminiHwnd,
            foregroundRootHwnd: geminiHwnd, foregroundRootOwnerHwnd: geminiHwnd,
            foregroundProcessId: appPid, currentProcessId: appPid,
            isWindowOwnedProcess: IsGeminiChild));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }
}
