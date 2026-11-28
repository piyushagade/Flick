using System.Diagnostics;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;
using Windows.System;

namespace Flick.App.Services;

/// <summary>
/// Provides Windows quick toggles (Bluetooth, Wi-Fi, NFC, Location, Airplane Mode,
/// Focus, Energy Saver, Mobile Hotspot, Night Light, Projection/Cast/Display Sharing).
/// </summary>
public static class QuickTogglesService
{
    private const string LocationConsentKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";

    private const string NightLightStateKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    public static async Task ToggleRadioAsync(RadioKind kind, string? nameFilter, string fallbackUri)
    {
        try
        {
            var access = await Radio.RequestAccessAsync();
            if (access == RadioAccessStatus.Allowed)
            {
                var radios = await Radio.GetRadiosAsync();
                var target = radios.FirstOrDefault(r =>
                    r.Kind == kind &&
                    (string.IsNullOrEmpty(nameFilter) ||
                     r.Name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase)));

                if (target is not null)
                {
                    var next = target.State == RadioState.On ? RadioState.Off : RadioState.On;
                    await target.SetStateAsync(next);
                    return;
                }
            }
        }
        catch
        {
            // Fall through to Settings URI.
        }

        _ = await Launcher.LaunchUriAsync(new Uri(fallbackUri));
    }

    public static bool ToggleLocationAccess()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(LocationConsentKeyPath, writable: true);
            if (key is null) return false;

            string current = key.GetValue("Value") as string ?? "Allow";
            string next = string.Equals(current, "Deny", StringComparison.OrdinalIgnoreCase) ? "Allow" : "Deny";
            key.SetValue("Value", next, RegistryValueKind.String);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task ToggleHotspotAsync()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is not null)
            {
                var mgr = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                if (mgr.TetheringOperationalState == TetheringOperationalState.On)
                {
                    await mgr.StopTetheringAsync();
                }
                else
                {
                    await mgr.StartTetheringAsync();
                }
                return;
            }
        }
        catch
        {
            // Fall through to Settings URI.
        }

        _ = await Launcher.LaunchUriAsync(new Uri("ms-settings:network-mobilehotspot"));
    }

    public static void ToggleEnergySaver()
    {
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/q SCHEME_CURRENT SUB_ENERGYSAVER ESBATTTHRESHOLD")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            string output = proc?.StandardOutput.ReadToEnd() ?? string.Empty;
            proc?.WaitForExit(1500);

            bool isAlwaysOn = output.Contains("0x00000064", StringComparison.OrdinalIgnoreCase);
            string nextThreshold = isAlwaysOn ? "20" : "100";

            Process.Start(new ProcessStartInfo("powercfg.exe", $"/setdcvalueindex SCHEME_CURRENT SUB_ENERGYSAVER ESBATTTHRESHOLD {nextThreshold}")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            })?.WaitForExit(1000);

            Process.Start(new ProcessStartInfo("powercfg.exe", "/setactive SCHEME_CURRENT")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            })?.WaitForExit(1000);
        }
        catch
        {
            _ = Launcher.LaunchUriAsync(new Uri("ms-settings:batterysaver"));
        }
    }

    public static void ToggleNightLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(NightLightStateKeyPath, writable: true);
            if (key?.GetValue("Data") is byte[] data && data.Length >= 25)
            {
                bool isOn = data[18] == 0x15 && data.Length >= 43 && data[23] == 0x10 && data[24] == 0x00;
                byte[] next;
                if (isOn)
                {
                    next = new byte[data.Length - 2];
                    Array.Copy(data, 0, next, 0, 23);
                    Array.Copy(data, 25, next, 23, data.Length - 25);
                    next[18] = 0x13;
                }
                else
                {
                    next = new byte[data.Length + 2];
                    Array.Copy(data, 0, next, 0, 23);
                    next[23] = 0x10;
                    next[24] = 0x00;
                    Array.Copy(data, 23, next, 25, data.Length - 23);
                    next[18] = 0x15;
                }

                // Bump the embedded CloudStore timestamp byte so Windows Shell picks up the change immediately.
                for (int i = 10; i < 14 && i < next.Length; i++)
                {
                    if (next[i] < 0xFF)
                    {
                        next[i]++;
                        break;
                    }
                }

                key.SetValue("Data", next, RegistryValueKind.Binary);
                return;
            }
        }
        catch
        {
            // Fall through to Settings URI.
        }

        _ = Launcher.LaunchUriAsync(new Uri("ms-settings:nightlight"));
    }
}
