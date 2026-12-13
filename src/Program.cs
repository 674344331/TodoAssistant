using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Reflection;

[assembly: AssemblyTitle("待办助手")]
[assembly: AssemblyVersion("2.0.1.0")]
[assembly: AssemblyInformationalVersion("2.0.1")]
// Compiled against .NET 3.5 reference assemblies; runtime selected by .exe.config.
namespace DeskTodo
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string dataDir = Compat.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskTodo");
            string smoke = null;
            bool isolated = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--data-dir" && i + 1 < args.Length) { dataDir = Path.GetFullPath(args[++i]); isolated = true; }
                else if (args[i] == "--smoke-test" && i + 1 < args.Length) { smoke = Path.GetFullPath(args[++i]); isolated = true; }
                else { MessageBox.Show("参数无效。支持 --data-dir 路径，以及内部验证参数 --smoke-test 文件路径。", "待办助手"); return 2; }
            }
            if (smoke != null && !Array.Exists(args, x => x == "--data-dir")) return 2;
            string identity;
            using (var sha = SHA256.Create()) identity = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(dataDir.ToUpperInvariant()))).Replace("-", "").Substring(0, 24);
            bool first;
            using (var mutex = new Mutex(true, "Local\\DeskTodo_" + identity, out first))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\DeskTodo_Wake_" + identity))
            {
                if (!first) { wake.Set(); return 0; }
                try
                {
                    Directory.CreateDirectory(dataDir);
                    using (var store = new TodoStore(dataDir))
                    {
                        var settings = SettingsStore.Load(dataDir);
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        var window = new MainWindow(store, settings, isolated, smoke != null);
                        // Prepare the peer on the UI thread before any WM_GETOBJECT
                        // request can re-enter legacy WPF during the first layout.
                        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(window);
                        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                        timer.Tick += delegate { if (wake.WaitOne(0)) window.Reveal(); };
                        timer.Start();
                        app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
                        {
                            e.Handled = true;
                            if (smoke != null)
                            {
                                File.WriteAllText(smoke + ".result.txt", e.Exception.ToString(), Encoding.UTF8);
                                app.Shutdown(1);
                                return;
                            }
                            MessageBox.Show(window, "操作未完成，请重试。\n" + e.Exception.Message, "待办助手", MessageBoxButton.OK, MessageBoxImage.Error);
                        };
                        if (smoke != null)
                        {
                            window.Loaded += delegate { window.Left = -10000; window.Top = -10000; };
                            app.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                try { window.RunSmokeTest(smoke); File.WriteAllText(smoke + ".result.txt", "PASS: WPF startup/rendering, add/check/history restore, rotation, compact dimensions at fonts 10/20, pin styles/rotation/draft/restore, stable pin position/debounce, automatic pages/wheel pause, custom colors/drafts/hex input, resizing persistence/pin lock, reorder UI/context actions, tray palette-only reset/pinned state, image import/layout/fallback/backup, planned dates/today completed strikethrough/future list/day, monthly and annual calendar groups/progress/period snapshots/cross-day attribution/reference jumps/inline editing/scroll retention/filter-safe creation and screen bounds, hidden pinned theme recovery, snap distance/overshoot/native dock handle, pin and motion lifecycle, reminder navigation and no-activate bubbles, reminder time selectors/effective-time warnings/wheel routing/mode gating/limits/persistence/compact layout, layered transparency/hollow controls/pinned alpha, daily entry and date reset, editing retry, stale row rejection, pinned edit context, reminder navigation, manual backup recovery, seven settings categories/about version/compact navigation, logs, NotifyIcon creation, hide/reveal. Isolated data; startup registry unchanged.\r\nRuntime: " + Environment.Version + "\r\nmscorlib: " + typeof(object).Assembly.GetName().Version + "\r\nOS: " + Environment.OSVersion.VersionString + "\r\nProcess bits: " + (IntPtr.Size * 8), Encoding.UTF8); app.Shutdown(0); }
                                catch (Exception e) { File.WriteAllText(smoke + ".result.txt", e.ToString(), Encoding.UTF8); app.Shutdown(1); }
                            }), DispatcherPriority.ApplicationIdle);
                        }
                        int code = app.Run(window);
                        timer.Stop();
                        window.Cleanup();
                        return code;
                    }
                }
                catch (Exception e)
                {
                    if (smoke != null) File.WriteAllText(smoke + ".result.txt", e.ToString(), Encoding.UTF8);
                    else MessageBox.Show("无法启动待办助手。原有数据不会被清空。\n\n" + e.Message + "\n\n数据目录：" + dataDir, "待办助手", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
