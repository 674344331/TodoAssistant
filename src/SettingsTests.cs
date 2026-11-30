using System;
using System.IO;
using System.Text;

namespace DeskTodo
{
    internal static class SettingsTests
    {
        // Called by the console test runner; all data stays inside its isolated root.
        internal static void Run(string root)
        {
            string directory = Path.Combine(root, "settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "settings.json");

            // A real pre-width payload must acquire the missing default during JSON
            // deserialization (field initializers alone are not enough).
            File.WriteAllText(file, "{\"AutoRotate\":false,\"RotationSeconds\":17,\"PauseOnHover\":false,\"WindowHeight\":480,\"BackgroundOpacity\":0.35,\"AlwaysOnTop\":true,\"LockPosition\":true,\"Startup\":false,\"Left\":-345,\"Top\":34,\"Scope\":\"month\",\"FontSize\":12}", new UTF8Encoding(false));
            UserSettings loaded = SettingsStore.Load(directory);
            Check(loaded.WindowWidth == 400 && loaded.WindowHeight == 480 && loaded.FontSize == 12 && loaded.BackgroundOpacity == 0.35,
                "Legacy appearance settings did not migrate intact.");
            Check(!loaded.AutoRotate && loaded.RotationSeconds == 17 && !loaded.PauseOnHover && loaded.AlwaysOnTop && loaded.LockPosition && !loaded.Startup && loaded.Scope == "month" && loaded.Left == -345 && loaded.Top == 34,
                "Legacy preferences changed when adding width.");
            Check(String.IsNullOrEmpty(SettingsStore.Warning), "Valid legacy settings produced a warning.");
            Check(loaded.AutoPage && loaded.PageSeconds == 6, "Legacy settings did not acquire paging defaults.");
            File.WriteAllText(file, "{\"WindowWidth\":310,\"WindowHeight\":300,\"AutoRotate\":false}", new UTF8Encoding(false));
            loaded = SettingsStore.Load(directory);
            Check(loaded.WindowWidth == 310 && loaded.WindowHeight == 300 && !loaded.AutoRotate && loaded.AutoPage && loaded.PageSeconds == 6 && String.IsNullOrEmpty(SettingsStore.Warning),
                "Pre-paging settings did not migrate without changing existing preferences.");

            var compact = new UserSettings { WindowWidth = 260, WindowHeight = 220, FontSize = 10, BackgroundOpacity = 0.10, AutoPage = false, PageSeconds = 3 };
            SettingsStore.Save(directory, compact);
            loaded = SettingsStore.Load(directory);
            Check(loaded.WindowWidth == 260 && loaded.WindowHeight == 220 && loaded.FontSize == 10 && loaded.BackgroundOpacity == 0.10,
                "New compact limits did not survive save and reload.");
            Check(String.IsNullOrEmpty(SettingsStore.Warning), "Compact settings produced a warning.");
            Check(!loaded.AutoPage && loaded.PageSeconds == 3, "Disabled paging and its minimum interval did not survive reload.");
            compact.WindowWidth = 900; compact.WindowHeight = 1000; compact.FontSize = 20; compact.BackgroundOpacity = 1;
            compact.AutoPage = true; compact.PageSeconds = 60;
            SettingsStore.Save(directory, compact);
            loaded = SettingsStore.Load(directory);
            Check(loaded.WindowWidth == 900 && loaded.WindowHeight == 1000 && loaded.FontSize == 20 && loaded.BackgroundOpacity == 1,
                "Maximum limits did not survive save and reload.");
            Check(loaded.AutoPage && loaded.PageSeconds == 60, "Enabled paging and its maximum interval did not survive reload.");

            foreach (int seconds in new[] { 2, 61, int.MinValue, int.MaxValue })
            {
                var invalidPage = new UserSettings { AutoPage = false, PageSeconds = seconds };
                Check(invalidPage.Normalize() && invalidPage.PageSeconds == 6 && !invalidPage.AutoPage,
                    "Invalid page interval was accepted or changed the paging switch: " + seconds);
            }

            foreach (double value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 259.0, 901.0 })
            {
                var invalid = new UserSettings { WindowWidth = value };
                Check(invalid.Normalize() && invalid.WindowWidth == 400, "Invalid width was accepted: " + value);
            }
            var invalidOther = new UserSettings { WindowHeight = 219, FontSize = 9, BackgroundOpacity = 0.09 };
            Check(invalidOther.Normalize() && invalidOther.WindowHeight == 560 && invalidOther.FontSize == 14 && invalidOther.BackgroundOpacity == 0.9,
                "Lower out-of-range settings did not restore defaults.");
            invalidOther.WindowHeight = 1001; invalidOther.FontSize = 21; invalidOther.BackgroundOpacity = 1.01;
            Check(invalidOther.Normalize() && invalidOther.WindowHeight == 560 && invalidOther.FontSize == 14 && invalidOther.BackgroundOpacity == 0.9,
                "Upper out-of-range settings did not restore defaults.");
            File.WriteAllText(file, "{\"WindowWidth\":259,\"WindowHeight\":220,\"FontSize\":10,\"BackgroundOpacity\":0.1,\"AutoPage\":false,\"PageSeconds\":61}", new UTF8Encoding(false));
            loaded = SettingsStore.Load(directory);
            Check(loaded.WindowWidth == 400 && loaded.WindowHeight == 220 && loaded.FontSize == 10 && loaded.BackgroundOpacity == 0.1 && !String.IsNullOrEmpty(SettingsStore.Warning),
                "Invalid saved width recovery damaged valid compact values or omitted its warning.");
            Check(!loaded.AutoPage && loaded.PageSeconds == 6, "Invalid saved page interval did not recover while preserving the disabled paging switch.");
            Console.WriteLine("PASS settings: legacy migration, compact and maximum roundtrips, paging preferences, invalid value recovery.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
