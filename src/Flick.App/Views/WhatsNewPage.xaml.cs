using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Flick.App.Views;

public sealed record ReleaseNoteItem(
    string Version,
    string Title,
    Visibility LatestVisibility,
    IReadOnlyList<string> Notes);

public sealed partial class WhatsNewPage : Page
{
    public WhatsNewPage()
    {
        InitializeComponent();

        ReleasesList.ItemsSource = new ReleaseNoteItem[]
        {
            new(
                "v1.11.1",
                "Task Switcher Focus & Alt+Tab Repeat Polish",
                Visibility.Visible,
                [
                    "Improved Task Switcher window activation using AttachThreadInput and BringWindowToTop so selected windows reliably come to the foreground.",
                    "Added Alt+Tab held-key repeat debouncing and refined Task Switcher navigation."
                ]),
            new(
                "v1.11.0",
                "Administrator Elevation & Elevated Startup",
                Visibility.Collapsed,
                [
                    "Added Administrator Elevation support (ElevationService) so Flick can send hooks, input, and window commands to elevated windows such as Admin Terminal.",
                    "Added Settings controls to run Flick as Administrator and register elevated startup with Windows."
                ]),
            new(
                "v1.10.1",
                "Ripple Overlay Flicker Fix",
                Visibility.Collapsed,
                [
                    "Fixed a brief visual flash when showing or hiding the gesture ripple overlay by rendering the initial frame before revealing the layered window."
                ]),
            new(
                "v1.10.0",
                "Custom Task Switcher & Enhanced Cat Lock Overlay",
                Visibility.Collapsed,
                [
                    "Added a custom Windows 11 Task Switcher with live window previews, app stacking, filtering, and optional Alt+Tab / Win+Tab replacement.",
                    "Redesigned the Cat Lock overlay and settings with richer visual feedback, customizable options, and smoother unlock controls.",
                    "Improved Sneak Window Portal and gesture engine responsiveness."
                ]),
            new(
                "v1.9.0",
                "Cat Lock, Multi-Display & Virtual Desktop Actions",
                Visibility.Collapsed,
                [
                    "Added Cat Lock: detects keyboard walks, suppresses stray keystrokes system-wide, plays playful audio feedback, and tracks attack analytics with a dedicated lock overlay.",
                    "Added multi-display window/cursor movement and virtual desktop window placement actions.",
                    "Improved Knock Pattern matching and updated localization across all 8 languages."
                ]),
            new(
                "v1.8.2",
                "Multi-Monitor Fullscreen & Under-Cursor Targeting Fixes",
                Visibility.Collapsed,
                [
                    "Fixed Auto-Pause on Fullscreen false positives for maximized desktop windows on secondary monitors without a taskbar.",
                    "Improved Window Under Cursor targeting so touchpad gestures and live HUD previews accurately resolve the window beneath the cursor."
                ]),
            new(
                "v1.8.1",
                "Startup Minimized & Sneak Multi-Monitor Polish",
                Visibility.Collapsed,
                [
                    "Fixed --minimized startup so Flick launches cleanly in the system tray without flashing or prematurely maximizing, while restoring maximized state when opened.",
                    "Improved Sneak Window Portal reliability across monitor/resolution changes with dynamic virtual-screen buffer sizing and topmost layered-window fallback."
                ]),
            new(
                "v1.8.0",
                "Reopen Closed Apps & Explorer Folders",
                Visibility.Collapsed,
                [
                    "Added Closed History tracking for recently closed desktop applications and File Explorer folders.",
                    "Added the ReopenClosed action and a quick-pick ClosedHistoryPickerWindow to restore closed windows or folders on demand.",
                    "Added Closed History Blacklist filtering in Settings to exclude specific background processes."
                ]),
            new(
                "v1.7.1",
                "Stationary-Anchor Touchpad Gestures & Pinch Refinement",
                Visibility.Collapsed,
                [
                    "Added support for multi-finger touchpad gestures where one or more fingers remain stationary while another finger draws or swipes.",
                    "Refined pinch detection to require opposing finger motion so stationary-anchor swipes are not misclassified as pinches.",
                    "Improved multi-finger template scoring and gesture recording behavior in Rules."
                ]),
            new(
                "v1.7.0",
                "Shape-Aware Gesture Matching & Finger Formation",
                Visibility.Collapsed,
                [
                    "Added Ignore Start Point & Ignore Aspect Ratio options for closed-loop and oval/circle gesture matching.",
                    "Added Match Finger Formation and Finger Spacing (Small, Medium, Large) constraints for multi-finger Precision Touchpad gestures.",
                    "Added Required Repetitions support for multi-step gesture sequences and improved gesture trail rendering."
                ]),
            new(
                "v1.6.0",
                "Multi-Language UI, Tray Quick Toggles & First-Run Onboarding",
                Visibility.Collapsed,
                [
                    "Added multi-language UI support across 8 locales (English, Spanish, French, German, Hindi, Japanese, Korean, and Simplified Chinese) with a Settings picker and first-run language prompt.",
                    "Added a first-run trigger selection dialog with microphone notice for Acoustic Knock Detection.",
                    "Added a modern Tray Popup with Quick Toggles and enhanced Sneak Window Portal controls."
                ]),
            new(
                "v1.5.0",
                "Text Expansion & Dynamic Snippet Templates",
                Visibility.Collapsed,
                [
                    "Added Text Expansion rules with OnDelimiter and Immediate trigger modes, plus Exact, CaseInsensitive, and SmartCase matching.",
                    "Added rich snippet templates supporting interactive {input}/{choice} prompts, {cursor} positioning, keystrokes, and delays.",
                    "Added Text Expansion management in Rules and global settings in Settings."
                ]),
            new(
                "v1.4.0",
                "System Event Triggers, Device Privacy & Touchpad Conflict Guard",
                Visibility.Collapsed,
                [
                    "Added System Event triggers (App Open/Close/Minimize/Focus, Session Lock/Unlock, Display On/Off, Start Menu, System Tray, and On Login) with optional process/title matching.",
                    "Added Device Privacy controls for global microphone mute/unmute and camera allow/deny toggling, plus quick-status toggles on the Dashboard.",
                    "Added Precision Touchpad Conflict detection in Settings and Home to identify and resolve Windows touchpad gestures that collide with active Flick rules."
                ]),
            new(
                "v1.3.0",
                "Sneak Window Portal & Modifier-Only Sequences",
                Visibility.Collapsed,
                [
                    "Added Sneak: a feathered, cursor-following circular portal to peek through the active window at windows underneath without Alt-Tabbing.",
                    "Supports both Single Window Lock (cycle with Middle-Click, Tab, or Left/Right Arrows) and All Behind Windows composite layout, plus live scroll-wheel resizing.",
                    "Added modifier-only sequential keyboard chords (such as Ctrl → Alt → Alt) with smooth async background capture and dirty-rect rendering."
                ]),
            new(
                "v1.2.0",
                "Acoustic Knock Detection & Surface Calibration",
                Visibility.Collapsed,
                [
                    "Added acoustic knock pattern detection using real-time FFT spectral bands, temporal decay ratios, and adaptive noise-floor gating.",
                    "Added Knock Surface Calibration (5× sample training and live detection tester) in Settings to distinguish Touchpad, Laptop Lid, and Desk knocks.",
                    "Added a live visual knock timeline in the rule editor showing each knock's peak amplitude and millisecond cadence."
                ]),
            new(
                "v1.1.0",
                "Keyboard Chords, Window Targeting & Dedicated Corners",
                Visibility.Collapsed,
                [
                    "Added simultaneous and sequential modifier-led keyboard chords via global low-level keyboard hook (WH_KEYBOARD_LL) with keystroke suppression.",
                    "Added global and per-rule Window Action Target options to act on either the Active Window or the Window Under Cursor.",
                    "Moved Screen Hot-Corners to its own dedicated Corners page and redesigned the Dashboard with vivid trigger engine controls."
                ]),
            new(
                "v1.0.0",
                "Mouse & Precision Touchpad Gestures",
                Visibility.Collapsed,
                [
                    "Initial release with global mouse stroke recognition and 2–5 finger Precision Touchpad swipes, taps, and pinches.",
                    "Includes glowing gesture trail overlays, liquid glass ripple feedback, app-scoped rules, and multi-step macro chains."
                ])
        };
    }
}
