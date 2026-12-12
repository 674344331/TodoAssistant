using System;
using System.Globalization;
using System.Runtime.Serialization;

namespace DeskTodo
{
    public sealed partial class UserSettings
    {
        [DataMember(Order = 30)] public bool DockEnabled = false;
        [DataMember(Order = 31)] public bool DockLeft = true;
        [DataMember(Order = 32)] public bool DockRight = true;
        [DataMember(Order = 33)] public bool DockTop = false;
        [DataMember(Order = 34)] public int DockOpenDelay = 250;
        [DataMember(Order = 35)] public int DockCloseDelay = 800;
        [DataMember(Order = 36)] public int DockHandleSize = 8;
        [DataMember(Order = 37)] public string DockEdge = "none";
        [DataMember(Order = 38)] public string DockMonitor = "";
        [DataMember(Order = 39)] public double DockOffset = 0.5;
        [DataMember(Order = 40)] public bool ReminderEnabled = true;
        [DataMember(Order = 41)] public string ReminderMode = "hourly";
        [DataMember(Order = 42)] public string ReminderTimes = "09:00,14:30,18:00";
        [DataMember(Order = 43)] public string ReminderStart = "00:00";
        [DataMember(Order = 44)] public string ReminderEnd = "23:59";
        [DataMember(Order = 45)] public string ReminderChannel = "smart";
        [DataMember(Order = 46)] public int ReminderBubbleSeconds = 8;
        [DataMember(Order = 47)] public int DockSnapPercent = 3;
        [DataMember(Order = 48)] public bool AnimationsEnabled = true;

        void InitializeFeatureDefaults()
        {
            DockEnabled = false; DockLeft = DockRight = true; DockTop = false;
            DockOpenDelay = 250; DockCloseDelay = 800; DockHandleSize = 8;
            DockEdge = "none"; DockMonitor = ""; DockOffset = 0.5;
            DockSnapPercent = 3; AnimationsEnabled = true;
            ReminderEnabled = true; ReminderMode = "hourly"; ReminderTimes = "09:00,14:30,18:00";
            ReminderStart = "00:00"; ReminderEnd = "23:59"; ReminderChannel = "smart"; ReminderBubbleSeconds = 8;
        }
        internal static bool ValidClock(string value)
        {
            DateTime parsed;
            return value != null && DateTime.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);
        }
        internal static bool ValidReminderTimes(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length > 1500) return false;
            string[] parts = value.Split(',');
            if (parts.Length > 96) return false;
            foreach (string part in parts) if (!ValidClock(part.Trim())) return false;
            return true;
        }
        bool NormalizeFeatures()
        {
            bool changed = false;
            if (DockSnapPercent < 0 || DockSnapPercent > 20) { DockSnapPercent = 3; changed = true; }
            if (DockOpenDelay < 0 || DockOpenDelay > 2000) { DockOpenDelay = 250; changed = true; }
            if (DockCloseDelay < 200 || DockCloseDelay > 10000) { DockCloseDelay = 800; changed = true; }
            if (DockHandleSize < 4 || DockHandleSize > 16) { DockHandleSize = 8; changed = true; }
            if (DockEdge != "none" && DockEdge != "left" && DockEdge != "right" && DockEdge != "top") { DockEdge = "none"; changed = true; }
            if (!IsFinite(DockOffset) || DockOffset < 0 || DockOffset > 1) { DockOffset = 0.5; changed = true; }
            if (DockMonitor == null || DockMonitor.Length > 256) { DockMonitor = ""; changed = true; }
            if (ReminderMode != "hourly" && ReminderMode != "custom") { ReminderMode = "hourly"; changed = true; }
            if (!ValidReminderTimes(ReminderTimes)) { ReminderTimes = "09:00,14:30,18:00"; changed = true; }
            if (!ValidClock(ReminderStart)) { ReminderStart = "00:00"; changed = true; }
            if (!ValidClock(ReminderEnd)) { ReminderEnd = "23:59"; changed = true; }
            if (ReminderChannel != "smart" && ReminderChannel != "system" && ReminderChannel != "edge" && ReminderChannel != "bubble") { ReminderChannel = "smart"; changed = true; }
            if (ReminderBubbleSeconds < 3 || ReminderBubbleSeconds > 30) { ReminderBubbleSeconds = 8; changed = true; }
            return changed;
        }
    }
}
