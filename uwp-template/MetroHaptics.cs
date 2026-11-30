using System;
using System.Reflection;
using System.Threading.Tasks;
using Windows.ApplicationModel.ExtendedExecution;
using Windows.Data.Xml.Dom;
using Windows.System.Display;
using Windows.UI.Notifications;
using Windows.UI.Xaml;

namespace LumiaApp
{
    /// <summary>
    /// Foreground haptics + Background-safe Toast & ExtendedExecution helper
    /// for Windows 10 Mobile 1511+ (10.0.10586.0).
    /// </summary>
    public static class MetroHaptics
    {
        private static readonly Type _vibType = Type.GetType(
            "Windows.Phone.Devices.Notification.VibrationDevice, Windows, ContentType=WindowsRuntime");

        private static ExtendedExecutionSession _navSession;
        private static DisplayRequest _displayRequest;
        private static bool _isForeground = true;
        public static bool IsHapticsEnabled { get; set; } = true;

        public static bool IsSupported => _vibType != null;

        public static void InitializeVisibilityTracking()
        {
            if (Window.Current != null)
            {
                _isForeground = Window.Current.Visible;
                Window.Current.VisibilityChanged += (s, e) => { _isForeground = e.Visible; };
            }
        }

        /// <summary>
        /// Keeps GPS Geolocator alive when minimized or screen-locked (must be called in foreground).
        /// </summary>
        public static async Task<bool> StartNavigationSessionAsync(bool keepScreenOn = true)
        {
            InitializeVisibilityTracking();
            if (keepScreenOn && _displayRequest == null)
            {
                _displayRequest = new DisplayRequest();
                _displayRequest.RequestActive();
            }

            if (_navSession != null) return true;
            var session = new ExtendedExecutionSession
            {
                Reason = ExtendedExecutionReason.LocationTracking,
                Description = "Turn-by-turn GPS navigation"
            };
            session.Revoked += (s, e) => { _navSession = null; };
            var result = await session.RequestExtensionAsync();
            if (result == ExtendedExecutionResult.Allowed)
            {
                _navSession = session;
                return true;
            }
            session.Dispose();
            return false;
        }

        public static void StopNavigationSession()
        {
            _navSession?.Dispose();
            _navSession = null;
            _displayRequest?.RequestRelease();
            _displayRequest = null;
        }

        public static void Vibrate(int milliseconds)
        {
            if (!IsHapticsEnabled || _vibType == null || milliseconds <= 0 || milliseconds > 5000) return;
            try
            {
                var getDefault = _vibType.GetRuntimeMethod("GetDefault", Type.EmptyTypes);
                var device = getDefault?.Invoke(null, null);
                if (device == null) return;
                var vibrate = _vibType.GetRuntimeMethod("Vibrate", new[] { typeof(TimeSpan) });
                vibrate?.Invoke(device, new object[] { TimeSpan.FromMilliseconds(milliseconds) });
            }
            catch
            {
                // Ignore if device lacks vibration hardware
            }
        }

        /// <summary>Subtle, short pulse (~50 ms) for UI feedback or 200 m heads-up.</summary>
        public static void PulseSubtle() => Vibrate(50);

        /// <summary>Strong, lengthy vibration (~450 ms) for imminent 50 m turn.</summary>
        public static void PulseStrong() => Vibrate(450);

        /// <summary>
        /// 200 m turn warning: uses subtle vibration + tap in foreground,
        /// or Action Center + Lock Screen Toast (with OS vibration) if minimized/locked.
        /// </summary>
        public static void TriggerTurnHeadsUp200m(string instruction = "Prepare for upcoming turn in 200 meters", bool speak = true)
        {
            if (speak) { var _ = MetroAudio.SpeakAsync(instruction); }
            if (_isForeground)
            {
                if (IsHapticsEnabled) PulseSubtle();
                MetroAudio.PlayTap();
            }
            else
            {
                ShowNavigationToast("Upcoming turn (200 m)", instruction);
            }
        }

        /// <summary>
        /// 50 m imminent turn: uses strong double-pulse + chime in foreground,
        /// or Action Center + Lock Screen Toast (with OS vibration) if minimized/locked.
        /// </summary>
        public static async void TriggerTurnImminent50m(string instruction = "Turn ahead in 50 meters", bool speak = true)
        {
            if (speak) { var _ = MetroAudio.SpeakAsync(instruction); }
            if (_isForeground)
            {
                if (IsHapticsEnabled) Vibrate(400);
                MetroAudio.PlaySuccess();
                if (IsHapticsEnabled)
                {
                    await Task.Delay(520);
                    Vibrate(250);
                }
            }
            else
            {
                ShowNavigationToast("Turn now (50 m)", instruction);
            }
        }

        /// <summary>
        /// Sends a Toast Notification to Action Center & Lock Screen (replaces previous nav toast via Tag).
        /// </summary>
        public static void ShowNavigationToast(string title, string message)
        {
            try
            {
                string xml = "<toast>" +
                    "<visual><binding template='ToastGeneric'>" +
                    $"<text>{SecurityEscape(title)}</text>" +
                    $"<text>{SecurityEscape(message)}</text>" +
                    "</binding></visual>" +
                    "</toast>";
                var doc = new XmlDocument();
                doc.LoadXml(xml);
                var toast = new ToastNotification(doc)
                {
                    Tag = "nav_turn",
                    Group = "navigation"
                };
                ToastNotificationManager.CreateToastNotifier().Show(toast);
            }
            catch
            {
                // Ignore toast failures
            }
        }

        private static string SecurityEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
