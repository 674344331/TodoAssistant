using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskTodo
{
    // A layered top-level HWND with WS_EX_TRANSPARENT passes input to other
    // applications too. HTTRANSPARENT alone only walks windows on one thread.
    // Keep the restore pin in its own small owned HWND, outside that policy.
    internal sealed class PinnedOverlay : IDisposable
    {
        const int GwlExStyle = -20;
        const int TransparentStyle = 0x20, ToolWindowStyle = 0x80;
        const int LayeredStyle = 0x80000, NoActivateStyle = 0x08000000;
        const int ChangedStyles = TransparentStyle | NoActivateStyle;
        const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10, FrameChanged = 0x20;
        const int MouseActivate = 0x21, DoNotActivate = 3;
        readonly Window owner;
        readonly Action restore;
        FrameworkElement anchor;
        Window overlay;
        HwndSource ownerSource, overlaySource;
        IntPtr ownerHandle;
        int originalFlags;
        bool active, disposed, syncing, changingStyles, dockAnimating;
        PinWheelCapture wheelCapture;
        int wheelSession;

        public PinnedOverlay(Window owner, Action restore)
        {
            if (owner == null) throw new ArgumentNullException("owner");
            if (restore == null) throw new ArgumentNullException("restore");
            this.owner = owner;
            this.restore = restore;
            owner.LocationChanged += OwnerGeometryChanged;
            owner.SizeChanged += OwnerSizeChanged;
            owner.StateChanged += OwnerGeometryChanged;
            owner.IsVisibleChanged += OwnerVisibilityChanged;
            owner.Closed += OwnerClosed;
            owner.PreviewKeyDown += BlockKeys;
            owner.PreviewTextInput += BlockText;
        }

        public bool IsActive { get { return active; } }
        // The anchor's PointToScreen follows the temporary slide transform.
        // Suppress the separate clickable HWND until the final position settles.
        internal void SetDockAnimating(bool value)
        {
            if (disposed || dockAnimating == value) return;
            dockAnimating = value; Sync();
        }
        // Raw signed wheel delta; callers can accumulate high-resolution input.
        // Delivered on the owner's UI thread, including on Windows 7 where an
        // unfocused/no-activate pin does not receive ordinary WM_MOUSEWHEEL.
        public event Action<int> Wheel;
        internal bool IsWheelCaptureActive { get { return wheelCapture != null && wheelCapture.IsActive; } }
        internal IntPtr OverlayHandle { get { return overlay == null ? IntPtr.Zero : new WindowInteropHelper(overlay).Handle; } }
        internal bool IsOwnerClickThrough
        {
            get { return ownerHandle != IntPtr.Zero && IsWindow(ownerHandle) && (ReadStyle(ownerHandle) & (LayeredStyle | ChangedStyles)) == (LayeredStyle | ChangedStyles); }
        }

        public void Enter(FrameworkElement pinAnchor, Brush foreground, Brush background)
        {
            if (disposed) throw new ObjectDisposedException("PinnedOverlay");
            if (pinAnchor == null) throw new ArgumentNullException("pinAnchor");
            Exit();
            owner.UpdateLayout();
            ownerHandle = new WindowInteropHelper(owner).Handle;
            if (ownerHandle == IntPtr.Zero || !owner.IsVisible || !pinAnchor.IsVisible || pinAnchor.ActualWidth <= 0 || pinAnchor.ActualHeight <= 0)
                throw new InvalidOperationException("请在待办窗口显示完成后再固定展示。");
            int style = ReadStyle(ownerHandle);
            if ((style & LayeredStyle) == 0)
                throw new InvalidOperationException("当前窗口不支持透明展示。");
            originalFlags = style & ChangedStyles;
            anchor = pinAnchor;
            try
            {
                ownerSource = HwndSource.FromHwnd(ownerHandle);
                if (ownerSource != null) ownerSource.AddHook(OwnerHook);
                overlay = CreateOverlay(foreground, background);
                overlay.Owner = owner;
                active = true;
                Keyboard.Focus(null);
                FocusManager.SetFocusedElement(owner, null);
                Mouse.Capture(null);
                ApplyOwnerStyles(true);
                Sync();
            }
            catch
            {
                Exit();
                throw;
            }
        }

        void StartWheelCapture()
        {
            if (wheelCapture != null) return;
            int session = ++wheelSession;
            wheelCapture = new PinWheelCapture(OverlayHandle, delegate(int delta)
            {
                if (owner.Dispatcher.HasShutdownStarted || owner.Dispatcher.HasShutdownFinished) return;
                owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
                {
                    if (!active || disposed || dockAnimating || wheelSession != session || overlay == null || !overlay.IsVisible || !owner.IsVisible) return;
                    var handler = Wheel;
                    if (handler != null) handler(delta);
                }));
            });
        }

        Window CreateOverlay(Brush foreground, Brush background)
        {
            var pin = new Button
            {
                Content = CreatePinGlyph(foreground, true),
                Background = background ?? new SolidColorBrush(Color.FromArgb(1, 255, 255, 255)),
                Foreground = foreground, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), Focusable = false, IsTabStop = false,
                Cursor = Cursors.Hand, ToolTip = "点击恢复编辑；在图钉上滚动可翻页"
            };
            // A tiny nonzero-alpha backdrop keeps the full pin rectangle clickable
            // even if its supplied brush is completely transparent.
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter); template.VisualTree = border; pin.Template = template;
            System.Windows.Automation.AutomationProperties.SetName(pin, "取消固定，恢复编辑");
            pin.Click += delegate { if (active && !dockAnimating && owner.IsVisible && overlay != null && overlay.IsVisible) restore(); };
            var backing = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255)), Child = pin };
            var window = new Window
            {
                Title = "待办助手 · 取消固定", WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
                Background = Brushes.Transparent, ShowInTaskbar = false,
                ShowActivated = false, Focusable = false, Content = backing,
                Width = anchor.ActualWidth, Height = anchor.ActualHeight
            };
            window.SourceInitialized += delegate
            {
                IntPtr handle = new WindowInteropHelper(window).Handle;
                WriteStyle(handle, (ReadStyle(handle) | ToolWindowStyle | NoActivateStyle) & ~TransparentStyle);
                overlaySource = HwndSource.FromHwnd(handle);
                if (overlaySource != null) overlaySource.AddHook(OverlayHook);
            };
            return window;
        }

        public void Sync()
        {
            if (!active || overlay == null || syncing) return;
            syncing = true;
            try
            {
                if (dockAnimating || !owner.IsVisible || owner.WindowState == WindowState.Minimized || anchor == null || !anchor.IsVisible)
                {
                    if (overlay.IsVisible) overlay.Hide();
                    return;
                }
                owner.UpdateLayout();
                Point first = anchor.PointToScreen(new Point(0, 0));
                Point last = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
                if (last.X <= first.X || last.Y <= first.Y) return;
                var source = PresentationSource.FromVisual(owner);
                Matrix fromDevice = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformFromDevice : Matrix.Identity;
                Point dip = fromDevice.Transform(first);
                overlay.Left = dip.X; overlay.Top = dip.Y;
                overlay.Width = anchor.ActualWidth; overlay.Height = anchor.ActualHeight;
                overlay.Topmost = owner.Topmost;
                if (!overlay.IsVisible) overlay.Show();
                // PointToScreen produces physical pixels. Native positioning avoids
                // rounding drift with 125/150 percent DPI and negative monitor origins.
                int x = (int)Math.Floor(first.X), y = (int)Math.Floor(first.Y);
                int width = (int)Math.Ceiling(last.X) - x, height = (int)Math.Ceiling(last.Y) - y;
                if (!SetWindowPos(OverlayHandle, IntPtr.Zero, x, y, width, height, NoActivate | NoZOrder))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                ApplyOwnerStyles(true);
                // A pin entered during an animation has no native handle until
                // its first visible Sync. Never register a wheel hook for HWND 0.
                StartWheelCapture();
            }
            finally { syncing = false; }
        }

        public void Exit()
        {
            active = false;
            ++wheelSession;
            if (wheelCapture != null) { wheelCapture.Dispose(); wheelCapture = null; }
            if (ownerSource != null) { ownerSource.RemoveHook(OwnerHook); ownerSource = null; }
            // Restore only the flags this component changed; keep live Topmost,
            // visibility, and other WPF-managed styles intact.
            try
            {
                if (ownerHandle != IntPtr.Zero && IsWindow(ownerHandle)) ApplyOwnerStyles(false);
            }
            finally
            {
                if (overlaySource != null) { overlaySource.RemoveHook(OverlayHook); overlaySource = null; }
                Window old = overlay; overlay = null; anchor = null; ownerHandle = IntPtr.Zero;
                if (old != null) old.Close();
            }
        }

        void ApplyOwnerStyles(bool enable)
        {
            if (changingStyles) return;
            int style = ReadStyle(ownerHandle);
            int desired = enable ? style | ChangedStyles : (style & ~ChangedStyles) | originalFlags;
            if (desired == style) return;
            changingStyles = true;
            try
            {
                WriteStyle(ownerHandle, desired);
                if (!SetWindowPos(ownerHandle, IntPtr.Zero, 0, 0, 0, 0, NoMove | NoSize | NoZOrder | NoActivate | FrameChanged))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { changingStyles = false; }
        }

        IntPtr OwnerHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (active && message == MouseActivate) { handled = true; return new IntPtr(DoNotActivate); }
            return IntPtr.Zero;
        }
        IntPtr OverlayHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == MouseActivate) { handled = true; return new IntPtr(DoNotActivate); }
            return IntPtr.Zero;
        }
        void OwnerGeometryChanged(object sender, EventArgs e) { Sync(); }
        void OwnerSizeChanged(object sender, SizeChangedEventArgs e) { Sync(); }
        void OwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) { Sync(); }
        void OwnerClosed(object sender, EventArgs e) { Dispose(); }
        void BlockKeys(object sender, KeyEventArgs e) { if (active) e.Handled = true; }
        void BlockText(object sender, TextCompositionEventArgs e) { if (active) e.Handled = true; }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.LocationChanged -= OwnerGeometryChanged;
            owner.SizeChanged -= OwnerSizeChanged;
            owner.StateChanged -= OwnerGeometryChanged;
            owner.IsVisibleChanged -= OwnerVisibilityChanged;
            owner.Closed -= OwnerClosed;
            owner.PreviewKeyDown -= BlockKeys;
            owner.PreviewTextInput -= BlockText;
            Exit();
        }

        public static UIElement CreatePinGlyph(Brush color, bool pinned)
        {
            var canvas = new Canvas { Width = 18, Height = 18, IsHitTestVisible = false };
            var outline = new Path
            {
                Data = Geometry.Parse("M 6,2.5 L 12,2.5 M 7,3 L 7,7 L 4.5,10 L 13.5,10 L 11,7 L 11,3 M 9,10 L 9,16"),
                Stroke = color ?? Brushes.DimGray, StrokeThickness = 1.25,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            canvas.Children.Add(outline);
            if (!pinned) canvas.RenderTransform = new RotateTransform(25, 9, 9);
            return canvas;
        }

        // The hook lives on its own message-loop thread so slow WPF layout or
        // disk I/O cannot trigger Windows' LowLevelHooksTimeout. It only reads
        // native hit-test state and queues work; it never calls user UI code.
        sealed class PinWheelCapture : IDisposable
        {
            const int LowLevelMouseHook = 14, MouseWheelMessage = 0x20A;
            readonly IntPtr pin;
            readonly Action<int> deliver;
            readonly MouseHookProc callback;
            readonly object gate = new object();
            readonly ManualResetEvent ready = new ManualResetEvent(false);
            readonly Thread thread;
            IntPtr hook;
            Dispatcher dispatcher;
            Exception startError;
            volatile bool stopped;

            public PinWheelCapture(IntPtr pin, Action<int> deliver)
            {
                this.pin = pin; this.deliver = deliver;
                callback = OnMouse;
                thread = new Thread(Run) { IsBackground = true, Name = "Todo pin wheel" };
                thread.Start();
                if (!ready.WaitOne(3000, false))
                {
                    Dispose();
                    throw new InvalidOperationException("图钉滚轮监听启动超时，请重试。");
                }
                ready.Close();
                if (startError != null) { Dispose(); throw new InvalidOperationException("无法启用图钉滚轮翻页。", startError); }
            }
            public bool IsActive { get { lock (gate) { return !stopped && hook != IntPtr.Zero; } } }
            void Run()
            {
                try
                {
                    dispatcher = Dispatcher.CurrentDispatcher;
                    lock (gate)
                    {
                        if (!stopped)
                        {
                            hook = SetWindowsHookEx(LowLevelMouseHook, callback, GetModuleHandle(null), 0);
                            if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                        }
                    }
                }
                catch (Exception error) { startError = error; }
                finally { ready.Set(); }
                try { if (startError == null && !stopped) Dispatcher.Run(); }
                finally { ReleaseHook(); }
            }
            IntPtr OnMouse(int code, IntPtr message, IntPtr dataPointer)
            {
                if (code >= 0 && message.ToInt32() == MouseWheelMessage && !stopped)
                {
                    try
                    {
                        var data = (MouseHookData)Marshal.PtrToStructure(dataPointer, typeof(MouseHookData));
                        NativeRect rect;
                        // WindowFromPoint additionally excludes a pin hidden behind
                        // another application; a rectangle-only test would steal its wheel.
                        if (IsWindowVisible(pin) && GetWindowRect(pin, out rect) &&
                            data.Point.X >= rect.Left && data.Point.X < rect.Right &&
                            data.Point.Y >= rect.Top && data.Point.Y < rect.Bottom &&
                            WindowFromPoint(data.Point) == pin)
                        {
                            int delta = unchecked((short)(data.MouseData >> 16));
                            if (delta != 0 && !stopped)
                            {
                                deliver(delta);
                                return new IntPtr(1); // suppress exactly this pin wheel, once
                            }
                        }
                    }
                    // Never let a managed exception escape into the OS hook chain.
                    // If delivery fails, preserve ordinary mouse behavior.
                    catch (Exception) { }
                }
                return CallNextHookEx(IntPtr.Zero, code, message, dataPointer);
            }
            void ReleaseHook()
            {
                lock (gate)
                {
                    if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
                }
            }
            public void Dispose()
            {
                stopped = true;
                ReleaseHook();
                var loop = dispatcher;
                if (loop != null && !loop.HasShutdownStarted && !loop.HasShutdownFinished)
                    loop.BeginInvokeShutdown(DispatcherPriority.Send);
                // Do not join from the UI thread: a native hit test may be waiting
                // for that same UI message loop. The thread owns its delegate until exit.
            }
            [StructLayout(LayoutKind.Sequential)]
            struct NativePoint { public int X, Y; }
            [StructLayout(LayoutKind.Sequential)]
            struct NativeRect { public int Left, Top, Right, Bottom; }
            [StructLayout(LayoutKind.Sequential)]
            struct MouseHookData
            {
                public NativePoint Point;
                public uint MouseData, Flags, Time;
                public UIntPtr ExtraInfo;
            }
            delegate IntPtr MouseHookProc(int code, IntPtr message, IntPtr data);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr GetModuleHandle(string name);
            [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int kind, MouseHookProc callback, IntPtr module, uint threadId);
            [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool UnhookWindowsHookEx(IntPtr hook);
            [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
            [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool IsWindowVisible(IntPtr window);
            [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
            [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(NativePoint point);
        }

        // Off-screen, isolated integration check: a separately clickable pin
        // must never follow an in-flight transform or outlive a tray hide.
        internal static void RunDockMotionSmoke()
        {
            var anchor = new Border { Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            var root = new Grid(); root.Children.Add(anchor);
            var window = new Window { Content = root, Width = 320, Height = 250, Left = -10000, Top = -10000,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            try
            {
                window.Show(); window.UpdateLayout();
                int restores = 0;
                using (var pin = new PinnedOverlay(window, delegate { restores++; }))
                using (var dock = new EdgeDock(window, new DockOptions { Enabled = true }, delegate { return false; }, pin.Sync))
                {
                    dock.MotionChanged = pin.SetDockAnimating;
                    pin.Enter(anchor, Brushes.Black, Brushes.Transparent);
                    IntPtr firstHandle = pin.OverlayHandle;
                    Action<string> verifyPosition = delegate(string step)
                    {
                        if (!pin.IsOwnerClickThrough || !pin.IsWheelCaptureActive || !pin.overlay.IsVisible ||
                            (pin.overlay.PointToScreen(new Point()) - anchor.PointToScreen(new Point())).Length > 1.5)
                            throw new Exception("Pin " + step + ": clickThrough=" + pin.IsOwnerClickThrough + ", wheel=" + pin.IsWheelCaptureActive
                                + ", visible=" + pin.overlay.IsVisible + ", anchor=" + anchor.PointToScreen(new Point())
                                + ", overlay=" + (pin.overlay.IsVisible ? pin.overlay.PointToScreen(new Point()).ToString() : "hidden"));
                    };
                    verifyPosition("initial");
                    dock.BeginSlide(new Vector(-120, 0), true); pin.Sync();
                    var button = (Button)((Border)pin.overlay.Content).Child;
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (restores != 0 || pin.overlay.IsVisible || !pin.IsOwnerClickThrough || !pin.IsWheelCaptureActive)
                        throw new Exception("Moving content exposed a clickable floating pin or lost its native styles.");
                    dock.OnDragStarted(); verifyPosition("interrupted");
                    dock.BeginSlide(new Vector(0, -90), false); dock.HideToTray();
                    if (pin.overlay.IsVisible || pin.dockAnimating || window.IsVisible) throw new Exception("Tray hide left a moving pin visible.");
                    dock.Reveal(); verifyPosition("tray reveal");
                    if (firstHandle != pin.OverlayHandle) throw new Exception("Tray reveal unexpectedly replaced an active pin.");
                    dock.BeginSlide(new Vector(170, 0), false);
                    pin.Exit(); pin.Enter(anchor, Brushes.Black, Brushes.Transparent);
                    if (pin.overlay.IsVisible || pin.IsWheelCaptureActive || !pin.IsOwnerClickThrough)
                        throw new Exception("Mid-motion pin reconstruction exposed a prematurely interactive overlay.");
                    dock.OnDragStarted(); verifyPosition("recreated");
                    ((Button)((Border)pin.overlay.Content).Child).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (restores != 1) throw new Exception("The restored pin is not clickable.");
                }
            }
            finally { window.Close(); }
        }

        static int ReadStyle(IntPtr handle)
        {
            SetLastError(0);
            int value = GetWindowLong(handle, GwlExStyle);
            int error = Marshal.GetLastWin32Error();
            if (value == 0 && error != 0) throw new Win32Exception(error);
            return value;
        }
        static void WriteStyle(IntPtr handle, int value)
        {
            SetLastError(0);
            int previous = SetWindowLong(handle, GwlExStyle, value);
            int error = Marshal.GetLastWin32Error();
            if (previous == 0 && error != 0) throw new Win32Exception(error);
        }
        [DllImport("kernel32.dll")] static extern void SetLastError(uint error);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool IsWindow(IntPtr window);
    }
}
