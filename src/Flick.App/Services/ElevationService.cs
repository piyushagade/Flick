using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace Flick.App.Services;

/// <summary>
/// Helpers for checking and requesting Windows Administrator elevation (required by UIPI
/// to send hooks/input/window commands to elevated windows such as Admin Terminal).
/// </summary>
public static class ElevationService
{
    public static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool RestartAsAdministrator(bool minimized = false)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return false;
        }

        string args = $"--replace-pid {Environment.ProcessId}";
        if (minimized)
        {
            args += " --minimized";
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = args,
                Verb = "runas",
                UseShellExecute = true
            });

            App.RequestExit();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled UAC prompt
            return false;
        }
        catch
        {
            return false;
        }
    }
}
