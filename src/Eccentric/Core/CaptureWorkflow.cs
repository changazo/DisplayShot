using System;
using System.Globalization;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public static class DelayCaptureConfig
    {
        public static readonly int[] PresetSeconds = new int[] { 3, 5, 10 };
        public const int MinSeconds = 1;
        public const int MaxSeconds = 30;

        public static bool TryValidateDelay(int seconds, out string error)
        {
            if (seconds < MinSeconds || seconds > MaxSeconds)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Delay seconds must be between {0} and {1} (got {2}).",
                    MinSeconds,
                    MaxSeconds,
                    seconds);
                return false;
            }

            error = null;
            return true;
        }
    }

    public sealed class RepeatRegionState
    {
        IntRect _region;
        IntRect[] _monitorTopology;
        DateTime _capturedAtUtc;

        public RepeatRegionState()
        {
            _region = IntRect.Empty;
            _monitorTopology = null;
            _capturedAtUtc = DateTime.MinValue;
        }

        public RepeatRegionState(IntRect region, IntRect[] monitorTopology, DateTime capturedAtUtc)
        {
            _region = region;
            _monitorTopology = monitorTopology == null ? null : (IntRect[])monitorTopology.Clone();
            _capturedAtUtc = capturedAtUtc;
        }

        public IntRect Region
        {
            get { return _region; }
            set { _region = value; }
        }

        public IntRect[] MonitorTopology
        {
            get { return _monitorTopology; }
            set { _monitorTopology = value == null ? null : (IntRect[])value.Clone(); }
        }

        public DateTime CapturedAtUtc
        {
            get { return _capturedAtUtc; }
            set { _capturedAtUtc = value; }
        }

        public bool HasRegion
        {
            get { return !_region.IsEmpty; }
        }

        public bool TryValidateForRepeat(IntRect[] currentMonitors, out IntRect targetRect, out string code, out string error)
        {
            if (_region.IsEmpty)
            {
                targetRect = IntRect.Empty;
                code = "NO_PREVIOUS_REGION";
                error = "No previous capture region is recorded.";
                return false;
            }

            if (_monitorTopology == null || _monitorTopology.Length == 0)
            {
                targetRect = IntRect.Empty;
                code = "TOPOLOGY_CHANGED";
                error = "Previous monitor topology is missing; cannot safely repeat region.";
                return false;
            }

            if (!GeometryMath.TryValidateDesktopTopology(_monitorTopology, currentMonitors, _region, out error))
            {
                targetRect = IntRect.Empty;
                code = "TOPOLOGY_CHANGED";
                return false;
            }

            targetRect = _region;
            code = "OK";
            error = null;
            return true;
        }
    }

    public sealed class MonitorDescriptor
    {
        public MonitorDescriptor()
        {
            ScaleFactor = 1.0f;
            DeviceName = "";
        }

        public int Index { get; set; }
        public string DeviceName { get; set; }
        public IntRect Bounds { get; set; }
        public IntRect WorkingArea { get; set; }
        public float ScaleFactor { get; set; }
        public bool IsPrimary { get; set; }
    }

    public static class MonitorSelector
    {
        public static bool TrySelectUnderPoint(MonitorDescriptor[] monitors, int screenX, int screenY, out MonitorDescriptor selected, out string error)
        {
            selected = null;
            if (monitors == null || monitors.Length == 0)
            {
                error = "No monitors are available.";
                return false;
            }

            for (int i = 0; i < monitors.Length; i++)
            {
                MonitorDescriptor mon = monitors[i];
                if (mon == null || mon.Bounds.IsEmpty)
                {
                    continue;
                }
                if (mon.Bounds.Contains(screenX, screenY))
                {
                    selected = mon;
                    error = null;
                    return true;
                }
            }

            error = string.Format(
                CultureInfo.InvariantCulture,
                "Screen point ({0}, {1}) is not contained within any monitor.",
                screenX,
                screenY);
            return false;
        }

        public static bool TrySelectByIndex(MonitorDescriptor[] monitors, int index, out MonitorDescriptor selected, out string error)
        {
            selected = null;
            if (monitors == null || monitors.Length == 0)
            {
                error = "No monitors are available.";
                return false;
            }

            if (index < 0 || index >= monitors.Length)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Monitor index {0} is out of range [0, {1}].",
                    index,
                    monitors.Length - 1);
                return false;
            }

            MonitorDescriptor mon = monitors[index];
            if (mon == null || mon.Bounds.IsEmpty)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Monitor at index {0} has invalid or empty bounds.",
                    index);
                return false;
            }

            selected = mon;
            error = null;
            return true;
        }
    }
}
