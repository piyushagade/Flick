using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Flick.Core.History;

namespace Flick.App.Services;

/// <summary>
/// Tracks recently closed desktop applications and File Explorer folders in the background
/// and restores them on demand.
/// </summary>
public sealed class ClosedHistoryService : IDisposable
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60;
    private const uint GwlExStyle = 0xFFFFFFEC; // -20
    private const long WsExToolWindow = 0x00000080L;

    private static readonly Guid ClsidShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

    private static readonly HashSet<string> DefaultIgnoredExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe",
        "flick.exe",
        "searchhost.exe",
        "shellexperiencehost.exe",
        "startmenuexperiencehost.exe",
        "taskmgr.exe",
        "lockapp.exe",
        "applicationframehost.exe",
        "textinputhost.exe",
        "systemsettings.exe",
        "dwm.exe",
        "ctfmon.exe",
        "conhost.exe",
        "smartscreen.exe",
        "securityhealthsystray.exe",
        "widgets.exe",
        "widgetservice.exe"
    };

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public nint Buffer;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLengthW(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hWnd, [Out] char[] lpString, int nMaxCount);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(
        nint hProcess,
        uint dwFlags,
        [Out] char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        nint processHandle,
        int processInformationClass,
        nint processInformation,
        uint processInformationLength,
        out uint returnLength);

    private sealed record TrackedApp(uint Pid, string ExePath, string AppName, string Title, string? Arguments);

    private readonly CancellationTokenSource _cts = new();
    private readonly Func<IReadOnlyList<string>> _getIgnoredProcesses;
    private readonly Func<IReadOnlyList<string>> _getBlacklist;
    private readonly int _ownPid = Environment.ProcessId;
    private Thread? _appThread;
    private Thread? _explorerThread;
    private bool _started;
    private bool _disposed;

    public ClosedHistoryStore Store { get; }

    public event Action<ClosedHistoryEntry>? EntryRestored;

    public ClosedHistoryService(
        ClosedHistoryStore? store = null,
        Func<IReadOnlyList<string>>? getIgnoredProcesses = null,
        Func<IReadOnlyList<string>>? getBlacklist = null)
    {
        Store = store ?? new ClosedHistoryStore(maxItems: 30, storagePath: ClosedHistoryStore.DefaultStoragePath);
        _getIgnoredProcesses = getIgnoredProcesses ?? (() => []);
        _getBlacklist = getBlacklist ?? (() => []);
    }

    public void PurgeBlacklisted()
    {
        var blacklist = _getBlacklist();
        if (blacklist.Count == 0) return;

        Store.RemoveWhere(e =>
            ClosedHistoryStore.IsBlacklisted(e.TargetPath, e.DisplayName, e.WindowTitle, blacklist));
    }

    public void Start()
    {
        if (_started || _disposed) return;
        _started = true;

        _appThread = new Thread(RunAppTrackerLoop)
        {
            IsBackground = true,
            Name = "Flick.ClosedAppTracker"
        };
        _appThread.Start();

        _explorerThread = new Thread(RunExplorerTrackerLoop)
        {
            IsBackground = true,
            Name = "Flick.ClosedExplorerTracker"
        };
        _explorerThread.SetApartmentState(ApartmentState.STA);
        _explorerThread.Start();
    }

    public ClosedHistoryEntry? RestoreLatest(ClosedEntryKind? filter = null)
    {
        while (Store.PopLatest(filter) is { } entry)
        {
            if (TryLaunchEntry(entry))
            {
                EntryRestored?.Invoke(entry);
                return entry;
            }
        }
        return null;
    }

    public IReadOnlyList<ClosedHistoryEntry> RestoreBatch(int count, ClosedEntryKind? filter = null)
    {
        var restored = new List<ClosedHistoryEntry>();
        foreach (var entry in Store.PopBatch(count, filter))
        {
            if (TryLaunchEntry(entry))
            {
                restored.Add(entry);
                EntryRestored?.Invoke(entry);
            }
        }
        return restored;
    }

    public bool RestoreEntry(string id)
    {
        var entry = Store.RemoveById(id);
        if (entry is null) return false;

        if (TryLaunchEntry(entry))
        {
            EntryRestored?.Invoke(entry);
            return true;
        }
        return false;
    }

    private static bool TryLaunchEntry(ClosedHistoryEntry entry)
    {
        try
        {
            if (entry.Kind == ClosedEntryKind.Folder)
            {
                if (!Directory.Exists(entry.TargetPath)) return false;

                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    Arguments = $"\"{entry.TargetPath}\"",
                    UseShellExecute = true
                });
                return true;
            }

            if (!File.Exists(entry.TargetPath)) return false;

            string? workingDir = Path.GetDirectoryName(entry.TargetPath);
            var psi = new ProcessStartInfo(entry.TargetPath)
            {
                WorkingDirectory = string.IsNullOrEmpty(workingDir) ? "" : workingDir,
                UseShellExecute = true
            };

            if (!string.IsNullOrWhiteSpace(entry.Arguments))
            {
                psi.Arguments = entry.Arguments;
            }

            try
            {
                Process.Start(psi);
                return true;
            }
            catch when (!string.IsNullOrWhiteSpace(entry.Arguments))
            {
                // Retry without captured arguments in case args were transient/invalid
                psi.Arguments = string.Empty;
                Process.Start(psi);
                return true;
            }
        }
        catch
        {
            return false;
        }
    }

    private void RunAppTrackerLoop()
    {
        Dictionary<uint, TrackedApp>? prevApps = null;
        var argCache = new Dictionary<uint, string?>();

        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var currentApps = GetActiveApplications(argCache);

                if (prevApps is not null)
                {
                    foreach (var (pid, info) in prevApps)
                    {
                        if (!currentApps.ContainsKey(pid))
                        {
                            argCache.Remove(pid);
                            if (File.Exists(info.ExePath))
                            {
                                Store.PushApp(info.ExePath, info.AppName, info.Title, info.Arguments);
                            }
                        }
                    }
                }

                prevApps = currentApps;
            }
            catch
            {
                // Keep tracker resilient to transient Win32 errors.
            }

            _cts.Token.WaitHandle.WaitOne(1000);
        }
    }

    private Dictionary<uint, TrackedApp> GetActiveApplications(Dictionary<uint, string?> argCache)
    {
        var result = new Dictionary<uint, TrackedApp>();
        var userIgnored = new HashSet<string>(
            _getIgnoredProcesses().Select(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p : p + ".exe"),
            StringComparer.OrdinalIgnoreCase);

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;

            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, unchecked((int)GwlExStyle)).ToInt64();
            if ((exStyle & WsExToolWindow) != 0) return true;

            if (NativeMethods.GetWindowRect(hwnd, out var rect))
            {
                if (rect.Right - rect.Left < 60 || rect.Bottom - rect.Top < 60)
                {
                    return true;
                }
            }

            int titleLen = GetWindowTextLengthW(hwnd);
            if (titleLen <= 0) return true;

            char[] titleBuf = new char[titleLen + 1];
            int read = GetWindowTextW(hwnd, titleBuf, titleBuf.Length);
            if (read <= 0) return true;

            string title = new string(titleBuf, 0, read).Trim();
            if (string.IsNullOrEmpty(title) ||
                title == "Program Manager" ||
                title == "Windows Input Experience")
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownPid || result.ContainsKey(pid))
            {
                return true;
            }

            nint hProc = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (hProc == 0) return true;

            try
            {
                char[] pathBuf = new char[1024];
                uint size = (uint)pathBuf.Length;
                if (!QueryFullProcessImageNameW(hProc, 0, pathBuf, ref size) || size == 0)
                {
                    return true;
                }

                string fullPath = new(pathBuf, 0, (int)size);
                string exeName = Path.GetFileName(fullPath);
                string appName = Path.GetFileNameWithoutExtension(fullPath);
                var blacklist = _getBlacklist();
                if (DefaultIgnoredExecutables.Contains(exeName) ||
                    userIgnored.Contains(exeName) ||
                    ClosedHistoryStore.IsBlacklisted(fullPath, appName, title, blacklist))
                {
                    return true;
                }

                if (!argCache.TryGetValue(pid, out string? args))
                {
                    string? cmdLine = TryGetProcessCommandLine(hProc);
                    args = ClosedHistoryStore.ExtractArgumentsFromCommandLine(cmdLine, fullPath);
                    argCache[pid] = args;
                }

                result[pid] = new TrackedApp(pid, fullPath, appName, title, args);
            }
            finally
            {
                CloseHandle(hProc);
            }

            return true;
        }, 0);

        return result;
    }

    private static string? TryGetProcessCommandLine(nint hProcess)
    {
        uint bufSize = 4096;
        nint buf = Marshal.AllocHGlobal((int)bufSize);
        try
        {
            int status = NtQueryInformationProcess(hProcess, ProcessCommandLineInformation, buf, bufSize, out uint needed);
            if (status != 0 && needed > bufSize && needed <= 65536)
            {
                Marshal.FreeHGlobal(buf);
                bufSize = needed;
                buf = Marshal.AllocHGlobal((int)bufSize);
                status = NtQueryInformationProcess(hProcess, ProcessCommandLineInformation, buf, bufSize, out _);
            }

            if (status != 0) return null;

            var ustr = Marshal.PtrToStructure<UnicodeString>(buf);
            if (ustr.Length == 0 || ustr.Buffer == 0) return null;

            return Marshal.PtrToStringUni(ustr.Buffer, ustr.Length / 2);
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private void RunExplorerTrackerLoop()
    {
        HashSet<string>? prevFolders = null;

        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var currentFolders = GetOpenExplorerFolders();

                if (prevFolders is not null)
                {
                    var blacklist = _getBlacklist();
                    foreach (string folder in prevFolders)
                    {
                        if (!currentFolders.Contains(folder) &&
                            Directory.Exists(folder) &&
                            !ClosedHistoryStore.IsBlacklisted(folder, Path.GetFileName(folder), folder, blacklist))
                        {
                            Store.PushFolder(folder);
                        }
                    }
                }

                prevFolders = currentFolders;
            }
            catch
            {
                // Keep tracker resilient to transient COM errors.
            }

            _cts.Token.WaitHandle.WaitOne(750);
        }
    }

    private static HashSet<string> GetOpenExplorerFolders()
    {
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Type? shellWindowsType = Type.GetTypeFromCLSID(ClsidShellWindows);
        if (shellWindowsType is null) return folders;

        object? shellWindowsObj = null;
        try
        {
            shellWindowsObj = Activator.CreateInstance(shellWindowsType);
            if (shellWindowsObj is null) return folders;

            dynamic shellWindows = shellWindowsObj;
            int count = (int)shellWindows.Count;
            for (int i = 0; i < count; i++)
            {
                object? itemObj = null;
                try
                {
                    itemObj = shellWindows.Item(i);
                    if (itemObj is null) continue;

                    dynamic browser = itemObj;
                    string? locationUrl = browser.LocationURL as string;
                    string? folderPath = ClosedHistoryStore.DecodeExplorerFileUrl(locationUrl);
                    if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
                    {
                        folders.Add(folderPath);
                    }
                }
                catch
                {
                    // Individual shell window may close mid-enumeration.
                }
                finally
                {
                    if (itemObj is not null && Marshal.IsComObject(itemObj))
                    {
                        Marshal.FinalReleaseComObject(itemObj);
                    }
                }
            }
        }
        catch
        {
            // Ignore COM enumeration errors.
        }
        finally
        {
            if (shellWindowsObj is not null && Marshal.IsComObject(shellWindowsObj))
            {
                Marshal.FinalReleaseComObject(shellWindowsObj);
            }
        }

        return folders;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
