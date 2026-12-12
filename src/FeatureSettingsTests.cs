using System;
using System.IO;
using System.Text;

namespace DeskTodo
{
    internal static class FeatureSettingsTests
    {
        internal static void Run(string root)
        {
            string dir = Path.Combine(root, "feature-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\"WindowWidth\":280,\"Startup\":false,\"FontColor\":\"#123456\"}", new UTF8Encoding(false));
            var value = SettingsStore.Load(dir);
            Check(value.WindowWidth == 280 && !value.Startup && value.FontColor == "#123456", "Legacy preferences changed");
            Check(!value.DockEnabled && value.DockLeft && value.DockRight && !value.DockTop && value.DockEdge == "none", "Dock defaults missing on legacy data");
            Check(value.ReminderEnabled && value.ReminderMode == "hourly" && value.ReminderChannel == "smart", "Hourly reminder defaults missing");
            Check(value.DockSnapPercent == 3 && value.AnimationsEnabled, "Legacy settings lost snap/motion defaults");
            value.DockEnabled = true; value.DockLeft = false; value.DockTop = true; value.DockEdge = "top"; value.DockOffset = .25; value.DockMonitor = "test-screen";
            value.DockOpenDelay = 100; value.DockCloseDelay = 1200; value.DockHandleSize = 12;
            value.ReminderEnabled = false; value.ReminderMode = "custom"; value.ReminderTimes = "08:30,18:15";
            value.ReminderStart = "22:00"; value.ReminderEnd = "06:00"; value.ReminderChannel = "edge"; value.ReminderBubbleSeconds = 15;
            SettingsStore.Save(dir, value); value = SettingsStore.Load(dir);
            Check(value.DockEnabled && value.DockTop && !value.DockLeft && value.DockEdge == "top" && value.DockOffset == .25 && value.DockMonitor == "test-screen", "Dock preferences did not persist");
            Check(value.DockOpenDelay == 100 && value.DockCloseDelay == 1200 && value.DockHandleSize == 12, "Dock timing lost");
            Check(!value.ReminderEnabled && value.ReminderTimes == "08:30,18:15" && value.ReminderStart == "22:00" && value.ReminderEnd == "06:00" && value.ReminderChannel == "edge" && value.ReminderBubbleSeconds == 15, "Reminder preferences did not persist");
            foreach (int percent in new[] { 0, 20, 7 })
            {
                value.DockSnapPercent = percent; value.AnimationsEnabled = false; value.ReminderChannel = "bubble";
                SettingsStore.Save(dir, value); value = SettingsStore.Load(dir);
                Check(value.DockSnapPercent == percent && !value.AnimationsEnabled && value.ReminderChannel == "bubble", "Snap/motion/local bubble preferences did not survive reload");
            }
            value.DockSnapPercent = 101; value.Normalize();
            Check(value.DockSnapPercent == 3, "Invalid snap distance accepted");
            File.WriteAllText(path, "{\"DockEdge\":\"bottom\",\"DockOpenDelay\":-1,\"DockCloseDelay\":0,\"DockHandleSize\":99,\"DockOffset\":5,\"ReminderTimes\":\"25:00\",\"ReminderStart\":\"bad\",\"ReminderMode\":\"bad\",\"ReminderChannel\":\"bad\",\"ReminderBubbleSeconds\":100}", new UTF8Encoding(false));
            value = SettingsStore.Load(dir);
            Check(value.DockEdge == "none" && value.DockOpenDelay == 250 && value.DockCloseDelay == 800 && value.DockHandleSize == 8 && value.DockOffset == .5, "Invalid dock options were accepted");
            Check(value.ReminderMode == "hourly" && value.ReminderStart == "00:00" && value.ReminderChannel == "smart" && value.ReminderBubbleSeconds == 8 && UserSettings.ValidReminderTimes(value.ReminderTimes), "Invalid reminder options were accepted");
        }
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    }
}
