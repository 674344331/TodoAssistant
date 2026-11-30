using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeskTodo
{
    // Keep the application on the .NET 3.5 API surface while also allowing CLR 4.
    public static class Compat
    {
        public static bool IsNullOrWhiteSpace(string value)
        {
            if (value == null) return true;
            foreach (char character in value)
                if (!IsTitleWhitespace(character)) return false;
            return true;
        }

        // Use a fixed Unicode whitespace set. CLR 2 and CLR 4 disagree on
        // String.Trim (notably U+200B/U+FEFF and U+202F/U+205F), which must not
        // make a valid task unreadable after switching between those runtimes.
        public static string TrimTitle(string value)
        {
            if (value == null) return String.Empty;
            int start = 0, end = value.Length;
            while (start < end && IsTitleWhitespace(value[start])) ++start;
            while (end > start && IsTitleWhitespace(value[end - 1])) --end;
            return start == 0 && end == value.Length ? value : value.Substring(start, end - start);
        }

        private static bool IsTitleWhitespace(char value)
        {
            return (value >= '\u0009' && value <= '\u000d') || value == '\u0020'
                || value == '\u0085' || value == '\u00a0' || value == '\u1680'
                || (value >= '\u2000' && value <= '\u200a')
                || value == '\u2028' || value == '\u2029' || value == '\u202f'
                || value == '\u205f' || value == '\u3000';
        }

        public static string Combine(params string[] paths)
        {
            if (paths == null) throw new ArgumentNullException("paths");
            string result = String.Empty;
            foreach (string path in paths) result = Path.Combine(result, path);
            return result;
        }

        public static bool IsGuidN(string value)
        {
            if (value == null || value.Length != 32) return false;
            foreach (char character in value)
            {
                if (!((character >= '0' && character <= '9')
                    || (character >= 'a' && character <= 'f')
                    || (character >= 'A' && character <= 'F'))) return false;
            }
            return true;
        }

        public static bool IsRoundtripTimestamp(string value)
        {
            DateTimeOffset parsed;
            return DateTimeOffset.TryParseExact(value, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);
        }

        // FileStream.Flush(bool) arrived in .NET 4. Calling the Win32 primitive
        // after flushing the managed buffer retains the same disk flush guarantee
        // on Windows 7 RTM. SafeFileHandle keeps the handle alive during the call.
        public static void FlushToDisk(FileStream stream)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            stream.Flush();
            if (!FlushFileBuffers(stream.SafeFileHandle))
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException("无法将数据完整刷新到磁盘。", new Win32Exception(error));
            }
        }

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlushFileBuffers(SafeFileHandle file);
    }
}
