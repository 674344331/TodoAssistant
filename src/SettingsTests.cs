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
            Check(loaded.BackgroundColor == UserSettings.DefaultBackgroundColor && loaded.FontColor == UserSettings.DefaultFontColor,
                "Legacy settings did not acquire the original default colors.");
            Check(loaded.CustomColors.Length == 16 && Array.TrueForAll(loaded.CustomColors, delegate(int color) { return color == 0xFFFFFF; }) && loaded.BackgroundImage == "" && loaded.ImageOpacity == 0.35 && loaded.ImageLayout == "fill",
                "Legacy settings did not acquire default custom colors and an empty background image.");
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
            Colors(directory);
            CustomPaletteAndImages(directory);
            Console.WriteLine("PASS settings: legacy migration, compact limits, paging, colors, custom palette and image preferences, invalid value recovery.");
        }

        private static void Colors(string directory)
        {
            var settings = new UserSettings();
            Check(settings.BackgroundColor == "#F7FAF4" && settings.FontColor == "#23332E" && !settings.Normalize(),
                "New settings must preserve the previous default palette.");
            settings.BackgroundColor = "#102030"; settings.FontColor = "#eFeFeF"; settings.BackgroundOpacity = 0.42;
            SettingsStore.Save(directory, settings);
            UserSettings loaded = SettingsStore.Load(directory);
            Check(loaded.BackgroundColor == "#102030" && String.Equals(loaded.FontColor, "#EFEFEF", StringComparison.OrdinalIgnoreCase) && loaded.BackgroundOpacity == 0.42,
                "Custom colors or independent opacity did not survive save/reload.");
            Check(String.IsNullOrEmpty(SettingsStore.Warning), "Valid mixed-case color produced a warning.");

            foreach (string bad in new[] { null, "", "#FFF", "#FF102030", "102030", "red", "#12GG56", " #123456", "#123456 ", "#１２３４５６" })
            {
                var invalid = new UserSettings { BackgroundColor = bad, FontColor = "#ABCDEF", BackgroundOpacity = 0.35 };
                Check(invalid.Normalize() && invalid.BackgroundColor == UserSettings.DefaultBackgroundColor && invalid.FontColor == "#ABCDEF" && invalid.BackgroundOpacity == 0.35,
                    "Invalid background color recovery altered valid preferences: " + bad);
                invalid.FontColor = bad; invalid.BackgroundColor = "#012345";
                Check(invalid.Normalize() && invalid.FontColor == UserSettings.DefaultFontColor && invalid.BackgroundColor == "#012345" && invalid.BackgroundOpacity == 0.35,
                    "Invalid font color recovery altered valid preferences: " + bad);
            }

            string file = Path.Combine(directory, "settings.json");
            File.WriteAllText(file, "{\"BackgroundColor\":null,\"FontColor\":\"#ffcc00\",\"BackgroundOpacity\":0.65,\"AutoPage\":false}", new UTF8Encoding(false));
            loaded = SettingsStore.Load(directory);
            Check(loaded.BackgroundColor == UserSettings.DefaultBackgroundColor && String.Equals(loaded.FontColor, "#FFCC00", StringComparison.OrdinalIgnoreCase) && loaded.BackgroundOpacity == 0.65 && !loaded.AutoPage && !String.IsNullOrEmpty(SettingsStore.Warning),
                "Explicit null color did not recover without losing valid preferences.");
            File.WriteAllText(file, "{\"BackgroundColor\":\"#0A1B2C\",\"FontColor\":\"#FF112233\",\"BackgroundOpacity\":0.2}", new UTF8Encoding(false));
            loaded = SettingsStore.Load(directory);
            Check(loaded.BackgroundColor == "#0A1B2C" && loaded.FontColor == UserSettings.DefaultFontColor && loaded.BackgroundOpacity == 0.2 && !String.IsNullOrEmpty(SettingsStore.Warning),
                "ARGB font color was not rejected independently of opacity.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void CustomPaletteAndImages(string directory)
        {
            var first = new UserSettings(); var second = new UserSettings();
            first.CustomColors[0] = 0x0000FF;
            Check(second.CustomColors[0] == 0xFFFFFF, "Default palettes must not share a mutable array.");
            string image = "bg-" + new string('a', 64) + ".png";
            var settings = new UserSettings
            {
                BackgroundColor = "#102030", FontColor = "#F1F2F3", BackgroundOpacity = 0.43,
                BackgroundImage = image, ImageOpacity = 0.67, ImageLayout = "fit",
                WindowWidth = 330, WindowHeight = 440, FontSize = 15, AutoRotate = false,
                RotationSeconds = 11, PauseOnHover = false, AlwaysOnTop = true, LockPosition = true,
                Startup = false, Left = -123, Top = 45, Scope = "year", AutoPage = false, PageSeconds = 9
            };
            settings.CustomColors[0] = 0x0000FF; // red in COLORREF, not RGB
            settings.CustomColors[1] = 0xFF0000; // blue in COLORREF
            settings.CustomColors[15] = 0x563412;
            SettingsStore.Save(directory, settings);
            var loaded = SettingsStore.Load(directory);
            Check(loaded.CustomColors.Length == 16 && loaded.CustomColors[0] == 0x0000FF && loaded.CustomColors[1] == 0xFF0000 && loaded.CustomColors[15] == 0x563412,
                "Custom colors did not survive reload in exact COLORREF order.");
            Check(loaded.BackgroundImage == image && loaded.ImageLayout == "fit" && loaded.ImageOpacity == 0.67 && String.IsNullOrEmpty(SettingsStore.Warning),
                "Managed background image preferences did not survive reload.");

            // A palette reset is deliberately two assignments, not new UserSettings.
            loaded.BackgroundColor = UserSettings.DefaultBackgroundColor;
            loaded.FontColor = UserSettings.DefaultFontColor;
            SettingsStore.Save(directory, loaded);
            loaded = SettingsStore.Load(directory);
            Check(loaded.BackgroundColor == UserSettings.DefaultBackgroundColor && loaded.FontColor == UserSettings.DefaultFontColor
                && loaded.CustomColors[0] == 0x0000FF && loaded.CustomColors[1] == 0xFF0000 && loaded.CustomColors[15] == 0x563412
                && loaded.BackgroundImage == image && loaded.ImageLayout == "fit" && loaded.ImageOpacity == 0.67 && loaded.BackgroundOpacity == 0.43
                && loaded.WindowWidth == 330 && loaded.WindowHeight == 440 && loaded.FontSize == 15 && !loaded.AutoRotate && loaded.RotationSeconds == 11
                && !loaded.PauseOnHover && loaded.AlwaysOnTop && loaded.LockPosition && !loaded.Startup && loaded.Left == -123 && loaded.Top == 45
                && loaded.Scope == "year" && !loaded.AutoPage && loaded.PageSeconds == 9,
                "Resetting current colors changed the saved custom palette or other preferences.");

            var shortPalette = new UserSettings { CustomColors = new[] { 0x012345, -1, 0x1000000, 0 }, BackgroundColor = "#ABCDEF", BackgroundOpacity = 0.55 };
            Check(shortPalette.Normalize() && shortPalette.CustomColors.Length == 16 && shortPalette.CustomColors[0] == 0x012345
                && shortPalette.CustomColors[1] == 0xFFFFFF && shortPalette.CustomColors[2] == 0xFFFFFF && shortPalette.CustomColors[3] == 0
                && shortPalette.CustomColors[15] == 0xFFFFFF && shortPalette.BackgroundColor == "#ABCDEF" && shortPalette.BackgroundOpacity == 0.55,
                "Palette normalization lost valid slots or altered unrelated settings.");
            var oversized = new int[18]; for (int i = 0; i < oversized.Length; i++) oversized[i] = i;
            var longPalette = new UserSettings { CustomColors = oversized };
            Check(longPalette.Normalize() && longPalette.CustomColors.Length == 16 && longPalette.CustomColors[0] == 0 && longPalette.CustomColors[15] == 15,
                "Oversized custom palette was not truncated to its first sixteen entries.");
            var missingPalette = new UserSettings { CustomColors = null };
            Check(missingPalette.Normalize() && missingPalette.CustomColors.Length == 16 && Array.TrueForAll(missingPalette.CustomColors, delegate(int color) { return color == 0xFFFFFF; }),
                "Null custom palette did not recover to independent empty slots.");
            missingPalette.CustomColors = new int[0];
            Check(missingPalette.Normalize() && missingPalette.CustomColors[15] == 0xFFFFFF, "Empty custom palette did not recover.");

            foreach (string bad in new[] { null, "background.png", "../" + image, "..\\" + image, "C:\\" + image, "assets/" + image,
                " " + image, image + " ", "bg-" + new string('A', 64) + ".png", "bg-" + new string('g', 64) + ".png",
                "bg-" + new string('a', 63) + ".png", "bg-" + new string('a', 64) + ".PNG" })
            {
                var invalid = new UserSettings { BackgroundImage = bad, ImageOpacity = 0.2, ImageLayout = "stretch", BackgroundOpacity = 0.4 };
                Check(invalid.Normalize() && invalid.BackgroundImage == "" && invalid.ImageOpacity == 0.2 && invalid.ImageLayout == "stretch" && invalid.BackgroundOpacity == 0.4,
                    "Invalid image filename was accepted or changed other preferences: " + bad);
            }
            Check(UserSettings.IsValidBackgroundImageName("") && UserSettings.IsValidBackgroundImageName(image) && UserSettings.IsValidBackgroundImageName("bg-0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef.png"),
                "A valid managed image filename was rejected.");
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -0.01, 1.01 })
            {
                var invalid = new UserSettings { BackgroundImage = image, ImageOpacity = bad, ImageLayout = "fit" };
                Check(invalid.Normalize() && invalid.ImageOpacity == UserSettings.DefaultImageOpacity && invalid.BackgroundImage == image && invalid.ImageLayout == "fit",
                    "Invalid image opacity did not recover independently.");
            }
            foreach (string bad in new[] { null, "", "Fill", "tile", " fit " })
            {
                var invalid = new UserSettings { BackgroundImage = image, ImageOpacity = 0.7, ImageLayout = bad };
                Check(invalid.Normalize() && invalid.ImageLayout == "fill" && invalid.BackgroundImage == image && invalid.ImageOpacity == 0.7,
                    "Invalid image layout did not recover independently.");
            }
            foreach (string layout in new[] { "fill", "fit", "stretch" })
                foreach (double opacity in new[] { 0.0, 1.0 })
                {
                    settings.ImageLayout = layout; settings.ImageOpacity = opacity;
                    SettingsStore.Save(directory, settings); loaded = SettingsStore.Load(directory);
                    Check(loaded.ImageLayout == layout && loaded.ImageOpacity == opacity && loaded.BackgroundImage == image && String.IsNullOrEmpty(SettingsStore.Warning),
                        "Image layout or boundary opacity failed save/reload.");
                }
            string file = Path.Combine(directory, "settings.json");
            File.WriteAllText(file, "{\"CustomColors\":[255,-1,16777216,0],\"BackgroundImage\":\"../bad.png\",\"ImageOpacity\":0.25,\"ImageLayout\":\"fit\",\"BackgroundColor\":\"#102030\"}", new UTF8Encoding(false));
            loaded = SettingsStore.Load(directory);
            Check(loaded.CustomColors.Length == 16 && loaded.CustomColors[0] == 255 && loaded.CustomColors[1] == 0xFFFFFF && loaded.CustomColors[2] == 0xFFFFFF && loaded.CustomColors[3] == 0
                && loaded.BackgroundImage == "" && loaded.ImageOpacity == 0.25 && loaded.ImageLayout == "fit" && loaded.BackgroundColor == "#102030" && !String.IsNullOrEmpty(SettingsStore.Warning),
                "Invalid serialized palette/image settings did not recover without losing valid values.");
        }
    }
}
