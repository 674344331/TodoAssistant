using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace DeskTodo
{
    [DataContract]
    public sealed partial class UserSettings
    {
        public const double MinWindowWidth = 260, MaxWindowWidth = 900;
        public const double MinWindowHeight = 220, MaxWindowHeight = 1000;
        public const double MinFontSize = 10, MaxFontSize = 20;
        public const double MinBackgroundOpacity = 0.10, MaxBackgroundOpacity = 1;
        public const int MinPageSeconds = 3, MaxPageSeconds = 60;
        public const string DefaultBackgroundColor = "#F7FAF4";
        public const string DefaultFontColor = "#23332E";
        public const double DefaultImageOpacity = 0.35;

        [DataMember(Order = 1)] public bool AutoRotate = true;
        [DataMember(Order = 2)] public int RotationSeconds = 8;
        [DataMember(Order = 3)] public bool PauseOnHover = true;
        [DataMember(Order = 4)] public double WindowHeight = 560;
        [DataMember(Order = 5)] public double BackgroundOpacity = 0.9;
        [DataMember(Order = 6)] public bool AlwaysOnTop = false;
        [DataMember(Order = 7)] public bool LockPosition = false;
        [DataMember(Order = 8)] public bool Startup = true;
        [IgnoreDataMember] public double Left = double.NaN;
        [IgnoreDataMember] public double Top = double.NaN;
        [DataMember(Order = 11)] public string Scope = "day";
        [DataMember(Order = 12)] public double FontSize = 14;
        [DataMember(Order = 13)] public double WindowWidth = 400;
        [DataMember(Order = 14)] public bool AutoPage = true;
        [DataMember(Order = 15)] public int PageSeconds = 6;
        [DataMember(Order = 16)] public string BackgroundColor = DefaultBackgroundColor;
        [DataMember(Order = 17)] public string FontColor = DefaultFontColor;
        // COLORREF uses 0x00BBGGRR, exactly as Windows ColorDialog.CustomColors.
        [DataMember(Order = 18)] public int[] CustomColors = CreateDefaultCustomColors();
        [DataMember(Order = 19)] public string BackgroundImage = "";
        [DataMember(Order = 20)] public double ImageOpacity = DefaultImageOpacity;
        [DataMember(Order = 21)] public string ImageLayout = "fill";

        // JSON null means the user has not positioned the window yet.
        [DataMember(Name = "Left", Order = 9)]
        private double? SavedLeft
        {
            get { return IsFinite(Left) ? (double?)Left : null; }
            set { Left = value.HasValue ? value.Value : double.NaN; }
        }

        [DataMember(Name = "Top", Order = 10)]
        private double? SavedTop
        {
            get { return IsFinite(Top) ? (double?)Top : null; }
            set { Top = value.HasValue ? value.Value : double.NaN; }
        }

        [OnDeserializing]
        private void InitializeDefaults(StreamingContext context)
        {
            InitializeFeatureDefaults();
            AutoRotate = true;
            RotationSeconds = 8;
            PauseOnHover = true;
            WindowHeight = 560;
            BackgroundOpacity = 0.9;
            AlwaysOnTop = false;
            LockPosition = false;
            Startup = true;
            Left = double.NaN;
            Top = double.NaN;
            Scope = "day";
            FontSize = 14;
            WindowWidth = 400;
            AutoPage = true;
            PageSeconds = 6;
            BackgroundColor = DefaultBackgroundColor;
            FontColor = DefaultFontColor;
            CustomColors = CreateDefaultCustomColors();
            BackgroundImage = "";
            ImageOpacity = DefaultImageOpacity;
            ImageLayout = "fill";
        }

        public static int[] CreateDefaultCustomColors()
        {
            var colors = new int[16];
            for (int i = 0; i < colors.Length; i++) colors[i] = 0xFFFFFF;
            return colors;
        }

        internal static bool IsValidBackgroundImageName(string value)
        {
            if (value == "") return true;
            if (value == null || value.Length != 71 || !value.StartsWith("bg-", StringComparison.Ordinal) || !value.EndsWith(".png", StringComparison.Ordinal)) return false;
            for (int i = 3; i < 67; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        internal static bool IsValidColor(string value)
        {
            if (value == null || value.Length != 7 || value[0] != '#') return false;
            for (int i = 1; i < value.Length; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal bool Normalize()
        {
            bool changed = NormalizeFeatures();
            if (CustomColors == null || CustomColors.Length != 16)
            {
                int[] colors = CreateDefaultCustomColors();
                if (CustomColors != null) Array.Copy(CustomColors, colors, Math.Min(CustomColors.Length, colors.Length));
                CustomColors = colors;
                changed = true;
            }
            for (int i = 0; i < CustomColors.Length; i++)
            {
                if (CustomColors[i] < 0 || CustomColors[i] > 0xFFFFFF)
                {
                    CustomColors[i] = 0xFFFFFF;
                    changed = true;
                }
            }
            if (!IsValidBackgroundImageName(BackgroundImage))
            {
                BackgroundImage = "";
                changed = true;
            }
            if (!IsFinite(ImageOpacity) || ImageOpacity < 0 || ImageOpacity > 1)
            {
                ImageOpacity = DefaultImageOpacity;
                changed = true;
            }
            if (ImageLayout != "fill" && ImageLayout != "fit" && ImageLayout != "stretch")
            {
                ImageLayout = "fill";
                changed = true;
            }
            if (!IsValidColor(BackgroundColor))
            {
                BackgroundColor = DefaultBackgroundColor;
                changed = true;
            }
            if (!IsValidColor(FontColor))
            {
                FontColor = DefaultFontColor;
                changed = true;
            }
            if (RotationSeconds < 3 || RotationSeconds > 3600)
            {
                RotationSeconds = 8;
                changed = true;
            }
            if (PageSeconds < MinPageSeconds || PageSeconds > MaxPageSeconds)
            {
                PageSeconds = 6;
                changed = true;
            }
            if (!IsFinite(WindowWidth) || WindowWidth < MinWindowWidth || WindowWidth > MaxWindowWidth)
            {
                WindowWidth = 400;
                changed = true;
            }
            if (!IsFinite(WindowHeight) || WindowHeight < MinWindowHeight || WindowHeight > MaxWindowHeight)
            {
                WindowHeight = 560;
                changed = true;
            }
            if (!IsFinite(BackgroundOpacity) || BackgroundOpacity < MinBackgroundOpacity || BackgroundOpacity > MaxBackgroundOpacity)
            {
                BackgroundOpacity = 0.9;
                changed = true;
            }
            if (double.IsInfinity(Left)) { Left = double.NaN; changed = true; }
            if (double.IsInfinity(Top)) { Top = double.NaN; changed = true; }
            if (Scope != "day" && Scope != "month" && Scope != "year")
            {
                Scope = "day";
                changed = true;
            }
            if (!IsFinite(FontSize) || FontSize < MinFontSize || FontSize > MaxFontSize)
            {
                FontSize = 14;
                changed = true;
            }
            return changed;
        }
    }

    public static class SettingsStore
    {
        private static readonly object Gate = new object();
        public static string Warning { get; private set; }

        public static UserSettings Load(string dataDir)
        {
            if (Compat.IsNullOrWhiteSpace(dataDir)) throw new ArgumentException("数据目录不能为空。", "dataDir");
            lock (Gate)
            {
                Warning = string.Empty;
                string path = Compat.Combine(dataDir, "settings.json");
                if (!File.Exists(path)) return new UserSettings();
                try
                {
                    UserSettings settings = Read(path);
                    if (settings.Normalize())
                        Warning = "部分设置值超出范围，已恢复为默认值。";
                    return settings;
                }
                catch (Exception error)
                {
                    if (!IsMalformed(error)) throw;
                    string corrupt = Compat.Combine(dataDir, "settings.corrupt-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
                    // Never overwrite a corrupt source before a recovery copy exists.
                    File.Copy(path, corrupt, false);
                    string backup = path + ".bak";
                    if (File.Exists(backup))
                    {
                        try
                        {
                            UserSettings recovered = Read(backup);
                            recovered.Normalize();
                            Warning = "设置文件损坏，已读取上次备份；原文件保留在 " + corrupt;
                            return recovered;
                        }
                        catch (Exception backupError)
                        {
                            if (!IsMalformed(backupError)) throw;
                        }
                    }
                    Warning = "设置文件损坏，已使用默认设置；原文件保留在 " + corrupt;
                    return new UserSettings();
                }
            }
        }

        private static bool IsMalformed(Exception error)
        {
            return error is SerializationException || error is XmlException || error is FormatException || error is OverflowException || error is DecoderFallbackException;
        }

        private static UserSettings Read(string path)
        {
            if (new FileInfo(path).Length > 65536)
                throw new SerializationException("设置文件大小异常。");
            byte[] data = File.ReadAllBytes(path);
            EnsureSingleObject(data);
            var serializer = new DataContractJsonSerializer(typeof(UserSettings));
            using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(data, XmlDictionaryReaderQuotas.Max))
            {
                UserSettings settings = serializer.ReadObject(reader) as UserSettings;
                if (settings == null) throw new SerializationException("设置文件为空。");
                return settings;
            }
        }

        private static bool IsJsonWhitespace(char value)
        {
            return value == ' ' || value == '\t' || value == '\r' || value == '\n';
        }

        private static void EnsureSingleObject(byte[] data)
        {
            // The Framework JSON reader may stop at the first object and ignore trailing data.
            // Check the root boundary separately; the serializer validates all JSON inside it.
            string text = new UTF8Encoding(false, true).GetString(data);
            int start = text.Length > 0 && text[0] == '\ufeff' ? 1 : 0;
            while (start < text.Length && IsJsonWhitespace(text[start])) start++;
            if (start >= text.Length || text[start] != '{')
                throw new SerializationException("设置文件必须是一个 JSON 对象。");
            int depth = 0;
            bool quoted = false, escaped = false;
            for (int i = start; i < text.Length; i++)
            {
                char ch = text[i];
                if (quoted)
                {
                    if (escaped) escaped = false;
                    else if (ch == '\\') escaped = true;
                    else if (ch == '"') quoted = false;
                    continue;
                }
                if (ch == '"') quoted = true;
                else if (ch == '{') depth++;
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        for (int tail = i + 1; tail < text.Length; tail++)
                            if (!IsJsonWhitespace(text[tail])) throw new SerializationException("设置文件包含多余内容。");
                        return;
                    }
                }
            }
            throw new SerializationException("设置文件不完整。");
        }

        public static void Save(string dataDir, UserSettings settings)
        {
            if (Compat.IsNullOrWhiteSpace(dataDir)) throw new ArgumentException("数据目录不能为空。", "dataDir");
            if (settings == null) throw new ArgumentNullException("settings");
            lock (Gate)
            {
                settings.Normalize();
                Directory.CreateDirectory(dataDir);
                string path = Compat.Combine(dataDir, "settings.json");
                string temporary = Compat.Combine(dataDir, "settings." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    var serializer = new DataContractJsonSerializer(typeof(UserSettings));
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                    {
                        serializer.WriteObject(stream, settings);
                        Compat.FlushToDisk(stream);
                    }
                    if (File.Exists(path)) File.Replace(temporary, path, path + ".bak", true);
                    else File.Move(temporary, path);
                }
                finally
                {
                    if (File.Exists(temporary))
                    {
                        try { File.Delete(temporary); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
        }
    }

    public static class StartupManager
    {
        private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "DeskTodo";

        private static string Command
        {
            get
            {
                Assembly entry = Assembly.GetEntryAssembly();
                if (entry == null) throw new InvalidOperationException("无法确定程序路径，未修改开机启动项。");
                return "\"" + Path.GetFullPath(entry.Location) + "\"";
            }
        }

        public static bool IsEnabled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunPath, false))
            {
                if (key == null) return false;
                string value = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                return string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void SetEnabled(bool enabled)
        {
            if (enabled)
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunPath))
                {
                    if (key == null) throw new IOException("无法打开当前用户的启动项。");
                    key.SetValue(ValueName, Command, RegistryValueKind.String);
                }
            }
            else
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunPath, true))
                {
                    if (key != null) key.DeleteValue(ValueName, false);
                }
            }
        }
    }
}
