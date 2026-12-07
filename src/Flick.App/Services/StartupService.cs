using System.Diagnostics;
using Microsoft.Win32;

namespace Flick.App.Services;

/// <summary>
/// Manages Windows startup registration via HKCU Run or Task Scheduler (for elevated mode).
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Flick";
    private const string TaskName = "Flick";

    public static void SetStartWithWindows(bool enabled, bool runAsAdmin = false)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (enabled && runAsAdmin && !string.IsNullOrEmpty(exePath))
            {
                if (TryRegisterElevatedTask(exePath))
                {
                    RemoveRunRegistryEntry();
                    return;
                }
            }
            else
            {
                TryDeleteElevatedTask();
            }

            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(ValueName, $"\"{exePath}\" --minimized");
                }
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry/scheduler permission errors.
        }
    }

    private static void RemoveRunRegistryEntry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static bool TryRegisterElevatedTask(string exePath)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --minimized\" /SC ONLOGON /RL HIGHEST /F",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            proc?.WaitForExit(3000);
            return proc?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteElevatedTask()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{TaskName}\" /F",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            proc?.WaitForExit(3000);
        }
        catch
        {
            // Ignore if task doesn't exist
        }
    }
}
