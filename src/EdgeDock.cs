using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

namespace DeskTodo
{
    // These are independent of the serialized application settings. In particular,
    // a collapsed window never replaces the saved expanded bounds with off-screen bounds.
    internal sealed class DockOptions
    {
        public bool Enabled;
        public bool Left = true, Right = true, Top = true;
        public int OpenDelayMs = 250, CloseDelayMs = 800, HandleSize = 8, SnapPercent = 3;
        public bool Animations = true;
        public string Edge = "none", MonitorName = "";
        public double Offset = 0.5;

        internal DockOptions Copy()
        {
            return new DockOptions { Enabled = Enabled, Left = Left, Right = Right, Top = Top,
                OpenDelayMs = OpenDelayMs, CloseDelayMs = CloseDelayMs, HandleSize = HandleSize,
                Edge = Edge, MonitorName = MonitorName, Offset = Offset, SnapPercent = SnapPercent, Animations = Animations };
        }
        internal void Normalize()
        {
            OpenDelayMs = Math.Max(0, Math.Min(5000, OpenDelayMs));
            CloseDelayMs = Math.Max(200, Math.Min(10000, CloseDelayMs));
            HandleSize = Math.Max(4, Math.Min(24, HandleSize));
            SnapPercent = Math.Max(0, Math.Min(20, SnapPercent));
            if (Edge != "left" && Edge != "right" && Edge != "top") Edge = "none";
            if (MonitorName == null) MonitorName = "";
            Offset = EdgeDockGeometry.Finite(Offset) ? Math.Max(0, Math.Min(1, Offset)) : 0.5;
        }
        internal bool Allows(string edge)
        {
            return Enabled && ((edge == "left" && Left) || (edge == "right" && Right) || (edge == "top" && Top));
        }
    }

    // All geometry here uses physical pixels, including negative monitor origins.
    // Conversions to WPF DIPs happen only when applying actual window bounds.
    internal static class EdgeDockGeometry
    {
        internal static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        static bool Valid(Rect value) { return !value.IsEmpty && Finite(value.Left) && Finite(value.Top) && Finite(value.Right) && Finite(value.Bottom) && value.Width > 0 && value.Height > 0; }
        internal static Rect Expanded(Rect work, Size requested, string edge, double offset)
        {
            if (!Valid(work)) throw new ArgumentException("Invalid monitor work area.", "work");
            if (edge != "left" && edge != "right" && edge != "top") throw new ArgumentException("Only left, right and top docking is supported.", "edge");
            double width = Finite(requested.Width) ? Math.Max(1, Math.Min(work.Width, requested.Width)) : Math.Min(400, work.Width);
            double height = Finite(requested.Height) ? Math.Max(1, Math.Min(work.Height, requested.Height)) : Math.Min(560, work.Height);
            offset = Finite(offset) ? Math.Max(0, Math.Min(1, offset)) : 0.5;
            if (edge == "top") return new Rect(work.Left + (work.Width - width) * offset, work.Top, width, height);
            return new Rect(edge == "left" ? work.Left : work.Right - width, work.Top + (work.Height - height) * offset, width, height);
        }
        internal static double OffsetFor(Rect bounds, Rect work, string edge)
        {
            if (!Valid(bounds) || !Valid(work)) return 0.5;
            double available = edge == "top" ? work.Width - bounds.Width : work.Height - bounds.Height;
            if (available <= 0) return 0.5;
            double position = edge == "top" ? bounds.Left - work.Left : bounds.Top - work.Top;
            return Math.Max(0, Math.Min(1, position / available));
        }
        internal static string NearestEdge(Rect bounds, Rect work, DockOptions options)
        {
            if (options == null || !Valid(work)) return "none";
            double fraction = Math.Max(0, Math.Min(20, options.SnapPercent)) / 100.0;
            return NearestEdge(bounds, work, options, work.Width * fraction, work.Height * fraction);
        }
        internal static string NearestEdge(Rect bounds, Rect work, DockOptions options, double horizontalTolerance, double verticalTolerance)
        {
            if (options == null || !options.Enabled || !Valid(bounds) || !Valid(work)) return "none";
            if (bounds.Right <= work.Left || bounds.Left >= work.Right || bounds.Bottom <= work.Top || bounds.Top >= work.Bottom) return "none";
            horizontalTolerance = Finite(horizontalTolerance) ? Math.Max(0, horizontalTolerance) : 0;
            verticalTolerance = Finite(verticalTolerance) ? Math.Max(0, verticalTolerance) : 0;
            string best = "none"; double bestDistance = double.PositiveInfinity;
            foreach (string edge in new[] { "left", "right", "top" })
            {
                if (!options.Allows(edge)) continue;
                // Negative gaps mean the user has already dragged past an edge.
                // Rank by fraction of that screen axis, so a crossed edge wins
                // over a merely nearby one, even at a monitor corner.
                double distance = edge == "left" ? bounds.Left - work.Left : edge == "right" ? work.Right - bounds.Right : bounds.Top - work.Top;
                double tolerance = edge == "top" ? verticalTolerance : horizontalTolerance;
                double relative = distance / (edge == "top" ? work.Height : work.Width);
                if (distance <= tolerance && (relative < bestDistance || (relative == bestDistance && options.Edge == edge)))
                { best = edge; bestDistance = relative; }
            }
            return best;
        }
        internal static Rect Handle(Rect expanded, Rect work, string edge, double thickness, double length)
        {
            if (!Valid(expanded) || !Valid(work)) return Rect.Empty;
            thickness = Finite(thickness) ? Math.Max(1, thickness) : 8;
            length = Finite(length) ? Math.Max(1, length) : 60;
            if (edge == "top")
            {
                double w = Math.Min(work.Width, length), h = Math.Min(work.Height, thickness);
                return new Rect(Math.Max(work.Left, Math.Min(expanded.Left + (expanded.Width - w) / 2, work.Right - w)), work.Top, w, h);
            }
            if (edge == "left" || edge == "right")
            {
                double w = Math.Min(work.Width, thickness), h = Math.Min(work.Height, length);
                return new Rect(edge == "left" ? work.Left : work.Right - w,
                    Math.Max(work.Top, Math.Min(expanded.Top + (expanded.Height - h) / 2, work.Bottom - h)), w, h);
            }
            return Rect.Empty;
        }
    }

    // The clock is monotonic. Long gaps (sleep, debugger, a blocked UI thread)
    // restart the hover delay instead of causing a surprise collapse on resume.
    internal sealed class DockHoverTiming
    {
        double entered = -1, left = -1, previous = -1, holdUntil;
        internal void Reset(double now, int holdMilliseconds)
        {
            entered = left = -1; previous = now; holdUntil = now + Math.Max(0, holdMilliseconds);
        }
        internal int Step(double now, bool collapsed, bool pointerInside, bool paused, int openDelay, int closeDelay)
        {
            if (!EdgeDockGeometry.Finite(now)) return 0;
            if (previous >= 0 && (now < previous || now - previous > Math.Max(5000, closeDelay + 1000)))
            { Reset(now, 0); return 0; }
            previous = now;
            if (paused) { entered = left = -1; return 0; }
            if (collapsed)
            {
                left = -1;
                if (!pointerInside) { entered = -1; return 0; }
                if (entered < 0) entered = now;
                return now - entered >= openDelay ? 1 : 0;
            }
            entered = -1;
            if (pointerInside || now < holdUntil) { left = -1; return 0; }
            if (left < 0) left = now;
            return now - left >= closeDelay ? -1 : 0;
        }
    }

    // The edge handle deliberately has NO Owner. An owned window is automatically
    // hidden with its owner and cannot serve as the recovery handle for Hide().
    internal sealed class EdgeDock : IDisposable
    {
        readonly Window owner;
        readonly Func<bool> pauseAutoHide;
        readonly Action stateChanged;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly DockHoverTiming timing = new DockHoverTiming();
        readonly double originalMinWidth, originalMinHeight;
        DockOptions options;
        Window handle;
        HwndSource handleSource;
        bool collapsed, trayHidden, updating, disposed, menuOpen, geometryDirty;
        UIElement movingContent;
        Transform originalTransform;
        TranslateTransform slide;
        bool slidingOut, motionActive;
        internal Action<bool> MotionChanged { get; set; }
        double nextWorkAreaCheck;
        Rect expandedBounds = Rect.Empty, workArea = Rect.Empty;
        const int GwlExStyle = -20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
        const uint NoActivate = 0x10, NoZOrder = 0x4, NoSize = 0x1, NoMove = 0x2;

        public EdgeDock(Window owner, DockOptions options, Func<bool> pauseAutoHide, Action stateChanged)
        {
            if (owner == null) throw new ArgumentNullException("owner");
            this.owner = owner; this.pauseAutoHide = pauseAutoHide; this.stateChanged = stateChanged;
            originalMinWidth = owner.MinWidth; originalMinHeight = owner.MinHeight;
            this.options = options == null ? new DockOptions() : options.Copy(); this.options.Normalize();
            owner.Loaded += OwnerLoaded; owner.SizeChanged += OwnerSizeChanged;
            owner.IsVisibleChanged += OwnerVisibilityChanged; owner.Closed += OwnerClosed;
            timing.Reset(clock.Elapsed.TotalMilliseconds, 2000);
            if (OwnerReady && IsDocked) PositionExpanded();
        }
        public DockOptions Options { get { return options.Copy(); } }
        public bool IsDocked { get { return !disposed && options.Allows(options.Edge); } }
        public bool IsCollapsed { get { return collapsed && !disposed; } }
        public bool IsUpdatingWindow { get { return updating; } }
        public Rect HandleBounds { get { return !disposed && collapsed && !trayHidden && handle != null && handle.IsVisible ? WindowBounds(handle) : Rect.Empty; } }
        bool OwnerReady { get { return new WindowInteropHelper(owner).Handle != IntPtr.Zero; } }

        public void ApplyOptions(DockOptions value)
        {
            if (disposed) return;
            StopSlide();
            options = value == null ? new DockOptions() : value.Copy(); options.Normalize();
            if (!IsDocked)
            {
                if (collapsed && !trayHidden) Expand(false);
                HideHandle(); collapsed = false;
            }
            else if (OwnerReady) { PositionExpanded(); if (collapsed && !trayHidden) ShowHandle(); }
            timing.Reset(clock.Elapsed.TotalMilliseconds, 2000); Changed();
        }
        public void OnDragStarted()
        {
            if (disposed) return;
            StopSlide();
            timing.Reset(clock.Elapsed.TotalMilliseconds, 0);
        }
        public void OnDragCompleted()
        {
            if (disposed || !options.Enabled || collapsed || trayHidden || !owner.IsVisible) return;
            StopSlide();
            Rect bounds = WindowBounds(owner);
            // Use the monitor on which the drag ended. With adjacent displays
            // the title bar can cross a seam before most of the window does.
            NativePoint cursor;
            Forms.Screen screen = GetCursorPos(out cursor) && bounds.Contains(new Point(cursor.X, cursor.Y))
                ? Forms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y)) : ScreenFor(bounds);
            ApplyDragTarget(bounds, screen);
        }
        void ApplyDragTarget(Rect bounds, Forms.Screen screen)
        {
            Rect work = ScreenArea(screen);
            string edge = EdgeDockGeometry.NearestEdge(bounds, work, options);
            options.Edge = edge;
            if (edge != "none")
            {
                options.MonitorName = screen.DeviceName; options.Offset = EdgeDockGeometry.OffsetFor(bounds, work, edge);
                PositionExpanded();
                Matrix inverse = ToDevice(owner); inverse.Invert();
                Vector offset = inverse.Transform(bounds.TopLeft - expandedBounds.TopLeft);
                if (offset.Length > 100) offset *= 100 / offset.Length;
                StartSlide(offset, false);
            }
            else { options.MonitorName = ""; expandedBounds = bounds; HideHandle(); }
            timing.Reset(clock.Elapsed.TotalMilliseconds, 2000); Changed();
        }
        public void Tick()
        {
            if (disposed || !IsDocked || trayHidden || !OwnerReady) return;
            if (owner.WindowState == WindowState.Minimized) { timing.Reset(clock.Elapsed.TotalMilliseconds, 2000); return; }
            // Moving/resizing the taskbar does not necessarily raise the display
            // resolution event. Screen.WorkingArea also handles those changes.
            if (clock.Elapsed.TotalMilliseconds >= nextWorkAreaCheck)
            {
                nextWorkAreaCheck = clock.Elapsed.TotalMilliseconds + 1000;
                Forms.Screen screen = SavedScreen();
                if (ScreenArea(screen) != workArea || !String.Equals(screen.DeviceName, options.MonitorName, StringComparison.OrdinalIgnoreCase)) DisplayChanged();
            }
            bool paused = menuOpen || (pauseAutoHide != null && pauseAutoHide());
            if (geometryDirty && !paused) PositionExpanded();
            NativePoint point;
            if (!GetCursorPos(out point)) { timing.Reset(clock.Elapsed.TotalMilliseconds, 0); return; }
            Point pointer = new Point(point.X, point.Y);
            bool inside;
            if (collapsed)
            {
                Rect area = HandleBounds;
                // Do not reveal a handle covered by another native window.
                inside = !area.IsEmpty && area.Contains(pointer) && WindowFromPoint(point) == new WindowInteropHelper(handle).Handle;
            }
            else
            {
                if (!owner.IsVisible) return;
                // IsMouseOver is false for the click-through pinned main window.
                inside = WindowBounds(owner).Contains(pointer);
            }
            if (slide != null)
            {
                if (slidingOut && (inside || paused)) ReverseSlide();
                return;
            }
            int action = timing.Step(clock.Elapsed.TotalMilliseconds, collapsed, inside, paused, options.OpenDelayMs, options.CloseDelayMs);
            if (action > 0) Expand(false); else if (action < 0) Collapse();
        }
        public void Reveal()
        {
            if (disposed) return;
            trayHidden = false; Expand(true);
        }
        public void HideToTray()
        {
            if (disposed) return;
            trayHidden = true; collapsed = false; HideHandle();
            updating = true;
            try { owner.Hide(); } finally { updating = false; StopSlide(); }
            timing.Reset(clock.Elapsed.TotalMilliseconds, 2000); Changed();
        }
        public void CancelDock()
        {
            if (disposed) return;
            StopSlide();
            options.Edge = "none"; options.MonitorName = ""; trayHidden = false;
            Expand(true); Changed();
        }
        public void DisplayChanged()
        {
            if (disposed || !IsDocked || !OwnerReady) return;
            StopSlide();
            PositionExpanded();
            if (collapsed && !trayHidden) ShowHandle();
            timing.Reset(clock.Elapsed.TotalMilliseconds, 2000); Changed();
        }

        void Collapse()
        {
            if (!IsDocked || collapsed || trayHidden || !owner.IsVisible) return;
            PositionExpanded();
            if (!StartSlide(Outside(), true)) FinishCollapse();
        }
        void FinishCollapse()
        {
            if (!IsDocked || collapsed || trayHidden || !owner.IsVisible) return;
            // Create and show the recovery handle before hiding the main window.
            // If handle creation fails, the main window remains recoverable.
            ShowHandle(); collapsed = true;
            updating = true;
            try { owner.Hide(); }
            catch { collapsed = false; HideHandle(); throw; }
            finally { updating = false; }
            timing.Reset(clock.Elapsed.TotalMilliseconds, 0); Changed();
        }
        void Expand(bool explicitRequest)
        {
            if (disposed || trayHidden) return;
            bool fromHandle = collapsed;
            Vector offset = slide != null ? new Vector(slide.X, slide.Y) : new Vector();
            StopSlide();
            bool animate = fromHandle && IsDocked && options.Animations && MotionPreferences.Allowed && owner.Content is UIElement;
            if (animate) SetMotionState(true);
            updating = true;
            try
            {
                if (IsDocked && OwnerReady) PositionExpanded();
                bool oldActivation = owner.ShowActivated;
                try { owner.ShowActivated = false; if (!owner.IsVisible) owner.Show(); }
                finally { owner.ShowActivated = oldActivation; }
                if (owner.WindowState == WindowState.Minimized) owner.WindowState = WindowState.Normal;
                // Raise within the normal z-order without stealing keyboard focus.
                // Topmost remains the user's setting; no permanent topmost toggle.
                IntPtr window = new WindowInteropHelper(owner).Handle;
                if (window != IntPtr.Zero) SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, NoActivate | NoMove | NoSize);
                HideHandle(); collapsed = false;
            }
            catch { SetMotionState(false); throw; }
            finally { updating = false; }
            timing.Reset(clock.Elapsed.TotalMilliseconds, explicitRequest ? 2000 : 0); Changed();
            if (animate) BeginSlide(Outside(), false);
            else if (IsDocked && !fromHandle) StartSlide(offset, false);
        }
        Vector Outside()
        {
            if (options.Edge == "top") return new Vector(0, -owner.Height);
            return new Vector(options.Edge == "left" ? -owner.Width : owner.Width, 0);
        }

        // Move only the visual inside the final, clipped native window. No
        // intermediate off-screen geometry is saved or drawn on the next display.
        bool StartSlide(Vector offset, bool retract)
        {
            if (!options.Animations || !MotionPreferences.Allowed || offset.Length < 1) return false;
            return BeginSlide(offset, retract);
        }
        internal bool BeginSlide(Vector offset, bool retract)
        {
            StopSlide(true);
            movingContent = owner.Content as UIElement;
            if (movingContent == null) { SetMotionState(false); return false; }
            originalTransform = movingContent.RenderTransform;
            var translation = new TranslateTransform();
            var transforms = new TransformGroup();
            if (originalTransform != null && !originalTransform.Value.IsIdentity) transforms.Children.Add(originalTransform);
            transforms.Children.Add(translation);
            slide = translation; slidingOut = retract;
            SetMotionState(true);
            movingContent.RenderTransform = transforms;
            var duration = new Duration(TimeSpan.FromMilliseconds(retract ? 155 : 175));
            Func<double, DoubleAnimation> motion = delegate(double distance)
            {
                return new DoubleAnimation(retract ? 0 : distance, retract ? distance : 0, duration)
                { AccelerationRatio = retract ? 0.72 : 0, DecelerationRatio = retract ? 0 : 0.85 };
            };
            DoubleAnimation x = motion(offset.X), y = motion(offset.Y);
            x.Completed += delegate
            {
                if (slide != translation || disposed) return;
                if (retract && (menuOpen || (pauseAutoHide != null && pauseAutoHide()) || PointerOverExpanded()))
                { ReverseSlide(); return; }
                try { if (retract) FinishCollapse(); }
                finally { StopSlide(); }
            };
            translation.BeginAnimation(TranslateTransform.YProperty, y);
            translation.BeginAnimation(TranslateTransform.XProperty, x);
            return true;
        }
        bool PointerOverExpanded()
        {
            NativePoint p;
            return GetCursorPos(out p) && expandedBounds.Contains(new Point(p.X, p.Y));
        }
        void ReverseSlide()
        {
            Vector offset = new Vector(slide.X, slide.Y);
            StopSlide(true);
            if (!StartSlide(offset, false)) SetMotionState(false);
            timing.Reset(clock.Elapsed.TotalMilliseconds, 0);
        }
        void SetMotionState(bool active)
        {
            if (active == motionActive) return;
            motionActive = active;
            if (MotionChanged != null) MotionChanged(active);
        }
        void StopSlide() { StopSlide(false); }
        void StopSlide(bool replacing)
        {
            if (slide != null)
            {
                var previous = slide;
                slide = null; slidingOut = false;
                movingContent.RenderTransform = originalTransform;
                movingContent = null; originalTransform = null;
                previous.BeginAnimation(TranslateTransform.XProperty, null);
                previous.BeginAnimation(TranslateTransform.YProperty, null);
            }
            if (!replacing) SetMotionState(false);
        }
        void PositionExpanded()
        {
            if (!IsDocked || !OwnerReady) return;
            bool wasUpdating = updating; updating = true;
            try
            {
                Forms.Screen screen = SavedScreen();
                options.MonitorName = screen.DeviceName; workArea = ScreenArea(screen);
                Matrix scale = ToDevice(owner), inverse = scale; inverse.Invert();
                double width = EdgeDockGeometry.Finite(owner.Width) ? owner.Width : owner.ActualWidth;
                double height = EdgeDockGeometry.Finite(owner.Height) ? owner.Height : owner.ActualHeight;
                expandedBounds = EdgeDockGeometry.Expanded(workArea, new Size(Math.Max(1, width * Math.Abs(scale.M11)), Math.Max(1, height * Math.Abs(scale.M22))), options.Edge, options.Offset);
                Point first = inverse.Transform(expandedBounds.TopLeft), last = inverse.Transform(expandedBounds.BottomRight);
                owner.MinWidth = Math.Min(originalMinWidth, last.X - first.X);
                owner.MinHeight = Math.Min(originalMinHeight, last.Y - first.Y);
                owner.Width = last.X - first.X; owner.Height = last.Y - first.Y;
                owner.Left = first.X; owner.Top = first.Y;
                geometryDirty = false;
            }
            finally { updating = wasUpdating; }
        }
        Forms.Screen SavedScreen()
        {
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
                if (String.Equals(screen.DeviceName, options.MonitorName, StringComparison.OrdinalIgnoreCase)) return screen;
            // A disconnected saved monitor must recover to a visible primary monitor.
            if (!String.IsNullOrEmpty(options.MonitorName)) return Forms.Screen.PrimaryScreen;
            return ScreenFor(WindowBounds(owner));
        }
        static Forms.Screen ScreenFor(Rect bounds)
        {
            Forms.Screen best = Forms.Screen.PrimaryScreen; double bestArea = 0;
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
            {
                Rect overlap = Rect.Intersect(bounds, ScreenArea(screen));
                double area = overlap.IsEmpty ? 0 : overlap.Width * overlap.Height;
                if (area > bestArea) { best = screen; bestArea = area; }
            }
            return best;
        }
        static Rect ScreenArea(Forms.Screen screen)
        {
            var area = screen.WorkingArea; return new Rect(area.Left, area.Top, Math.Max(1, area.Width), Math.Max(1, area.Height));
        }
        static Matrix ToDevice(Window window)
        {
            var source = PresentationSource.FromVisual(window);
            Matrix scale = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice : Matrix.Identity;
            return scale.HasInverse ? scale : Matrix.Identity;
        }
        static Rect WindowBounds(Window window)
        {
            NativeRect bounds;
            IntPtr native = new WindowInteropHelper(window).Handle;
            if (native != IntPtr.Zero && GetWindowRect(native, out bounds) && bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
                return new Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            double left = EdgeDockGeometry.Finite(window.Left) ? window.Left : 0, top = EdgeDockGeometry.Finite(window.Top) ? window.Top : 0;
            double width = EdgeDockGeometry.Finite(window.Width) ? Math.Max(1, window.Width) : 400, height = EdgeDockGeometry.Finite(window.Height) ? Math.Max(1, window.Height) : 560;
            return Rect.Transform(new Rect(left, top, width, height), ToDevice(window));
        }

        void ShowHandle()
        {
            if (!IsDocked || trayHidden) return;
            EnsureHandle();
            Matrix scale = ToDevice(owner);
            bool horizontal = options.Edge == "top";
            Rect desired = EdgeDockGeometry.Handle(expandedBounds, workArea, options.Edge,
                options.HandleSize * Math.Abs(horizontal ? scale.M22 : scale.M11), 60 * Math.Abs(horizontal ? scale.M11 : scale.M22));
            if (desired.IsEmpty) return;
            // Before the handle's first Show it has no PresentationSource yet.
            // Both windows use the application's system-DPI awareness, so the
            // owner's transform supplies the correct initial DIP conversion.
            Matrix inverse = handleSource == null ? ToDevice(owner) : ToDevice(handle); inverse.Invert();
            Point first = inverse.Transform(desired.TopLeft), last = inverse.Transform(desired.BottomRight);
            handle.Left = first.X; handle.Top = first.Y; handle.Width = last.X - first.X; handle.Height = last.Y - first.Y;
            if (!handle.IsVisible) handle.Show();
            int x = (int)Math.Floor(desired.Left), y = (int)Math.Floor(desired.Top);
            SetWindowPos(new WindowInteropHelper(handle).Handle, new IntPtr(-1), x, y,
                (int)Math.Ceiling(desired.Right) - x, (int)Math.Ceiling(desired.Bottom) - y, NoActivate);
        }
        void EnsureHandle()
        {
            if (handle != null) return;
            var surface = new Border { Background = new SolidColorBrush(Color.FromRgb(63, 94, 76)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(228, 238, 230)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand, ToolTip = "展开待办 · 右键取消吸附" };
            surface.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; Reveal(); };
            var menu = new ContextMenu();
            var reveal = new MenuItem { Header = "展开待办" }; reveal.Click += delegate { Reveal(); }; menu.Items.Add(reveal);
            var cancel = new MenuItem { Header = "取消吸附" }; cancel.Click += delegate { CancelDock(); }; menu.Items.Add(cancel);
            var tray = new MenuItem { Header = "收起到托盘" }; tray.Click += delegate { HideToTray(); }; menu.Items.Add(tray);
            menu.Opened += delegate { menuOpen = true; };
            menu.Closed += delegate { menuOpen = false; timing.Reset(clock.Elapsed.TotalMilliseconds, 2000); };
            surface.ContextMenu = menu;
            handle = new Window { Title = "待办助手 · 屏幕边签", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false,
                Focusable = false, Topmost = true, Width = 8, Height = 60, Content = surface };
            System.Windows.Automation.AutomationProperties.SetName(surface, "展开待办助手");
            handle.SourceInitialized += delegate
            {
                IntPtr native = new WindowInteropHelper(handle).Handle;
                int styles = GetWindowLong(native, GwlExStyle);
                SetWindowLong(native, GwlExStyle, styles | WsExToolWindow | WsExNoActivate);
                handleSource = HwndSource.FromHwnd(native);
                if (handleSource != null) handleSource.AddHook(HandleHook);
            };
        }
        IntPtr HandleHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x21) { handled = true; return new IntPtr(3); } // WM_MOUSEACTIVATE / MA_NOACTIVATE
            return IntPtr.Zero;
        }
        void HideHandle() { if (handle != null && handle.IsVisible) handle.Hide(); }
        void OwnerLoaded(object sender, RoutedEventArgs e) { if (IsDocked) { PositionExpanded(); Changed(); } }
        void OwnerSizeChanged(object sender, SizeChangedEventArgs e) { if (!updating) geometryDirty = true; }
        void OwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (disposed || updating) return;
            StopSlide();
            if (!owner.IsVisible && !collapsed) { trayHidden = true; HideHandle(); }
            else if (owner.IsVisible) { trayHidden = false; collapsed = false; HideHandle(); timing.Reset(clock.Elapsed.TotalMilliseconds, 2000); }
        }
        void OwnerClosed(object sender, EventArgs e) { Dispose(); }
        void Changed() { if (!disposed && stateChanged != null) stateChanged(); }
        public void Dispose()
        {
            if (disposed) return;
            StopSlide();
            disposed = true;
            owner.Loaded -= OwnerLoaded; owner.SizeChanged -= OwnerSizeChanged;
            owner.IsVisibleChanged -= OwnerVisibilityChanged; owner.Closed -= OwnerClosed;
            if (handleSource != null) { handleSource.RemoveHook(HandleHook); handleSource = null; }
            if (handle != null) { handle.Close(); handle = null; }
            clock.Stop();
        }

        // Runs only when explicitly invoked by the application's isolated smoke
        // test. Both windows are fully transparent, non-activating and excluded
        // from mouse hit testing; no cursor movement or physical input is used.
        internal static void RunSmoke()
        {
            Window testWindow = null; EdgeDock dock = null;
            try
            {
                testWindow = new Window { Title = "待办助手 · 隔离吸附验证", Width = 400, Height = 320,
                    MinWidth = 260, MinHeight = 220, Left = -10000, Top = -10000,
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    AllowsTransparency = true, Background = Brushes.Transparent, Opacity = 0,
                    ShowActivated = false, ShowInTaskbar = false, Focusable = false };
                testWindow.SourceInitialized += delegate
                {
                    IntPtr hwnd = new WindowInteropHelper(testWindow).Handle;
                    SetWindowLong(hwnd, GwlExStyle, GetWindowLong(hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow | 0x20);
                };
                testWindow.Show();
                int changed = 0;
                dock = new EdgeDock(testWindow, new DockOptions { Enabled = true, Edge = "right", Animations = false }, delegate { return false; }, delegate { changed++; });
                var visual = new Border { Background = Brushes.Transparent };
                testWindow.Content = visual; testWindow.UpdateLayout();
                dock.EnsureHandle(); dock.handle.Opacity = 0;
                SmokeCheck(dock.handle.Owner == null, "Recovery handle must be independent of the hidden main window.");
                Rect original = WindowBounds(testWindow);
                SmokeCheck(dock.workArea.Contains(original), "Expanded smoke window is outside the selected work area.");
                IntPtr native = new WindowInteropHelper(testWindow).Handle;
                int preservedStyles = GetWindowLong(native, GwlExStyle) & (WsExNoActivate | 0x20);
                dock.Collapse();
                SmokeCheck(dock.IsCollapsed && !testWindow.IsVisible && !dock.HandleBounds.IsEmpty, "Collapse did not leave only the recovery handle.");
                SmokeCheck(WindowBounds(testWindow) == original, "Collapse moved the saved expanded bounds off screen.");
                SmokeCheck(!IsWindowVisible(native), "Collapsed native main window is still visible.");
                dock.Reveal();
                SmokeCheck(!dock.IsCollapsed && testWindow.IsVisible && dock.HandleBounds.IsEmpty, "Reveal did not restore the main window and hide the handle.");
                SmokeCheck(WindowBounds(testWindow) == original, "Reveal changed saved expanded geometry.");
                SmokeCheck((GetWindowLong(native, GwlExStyle) & (WsExNoActivate | 0x20)) == preservedStyles, "Reveal changed pinned click-through/no-activate styles.");
                SmokeCheck(GetForegroundWindow() != native && GetForegroundWindow() != new WindowInteropHelper(dock.handle).Handle, "Docking stole keyboard focus.");
                dock.Collapse(); dock.HideToTray(); dock.Tick();
                SmokeCheck(!testWindow.IsVisible && dock.HandleBounds.IsEmpty && !dock.handle.IsVisible, "Tray hide left a ghost recovery handle or main window.");
                dock.Reveal();
                SmokeCheck(testWindow.IsVisible && dock.IsDocked && !dock.IsCollapsed, "Tray reveal lost the docking preference.");
                foreach (string edge in new[] { "left", "right", "top" })
                {
                    DockOptions settings = dock.Options; settings.Edge = edge;
                    dock.ApplyOptions(settings); dock.Collapse();
                    SmokeCheck(dock.IsCollapsed && dock.workArea.Contains(dock.HandleBounds), "Recovery handle left its monitor work area: " + edge);
                    dock.Reveal();
                    Rect actual = WindowBounds(testWindow);
                    double gap = edge == "top" ? actual.Top - dock.workArea.Top : edge == "left" ? actual.Left - dock.workArea.Left : dock.workArea.Right - actual.Right;
                    SmokeCheck(Math.Abs(gap) <= 1, "Expanded owner did not touch its work area: " + edge);
                    var transform = visual.RenderTransform;
                    SmokeCheck(!dock.StartSlide(dock.Outside(), true) && dock.slide == null, "Disabled animations started a slide.");
                    // Exercise the clocks independently of Windows' animation
                    // preference, without moving or activating a visible HWND.
                    SmokeCheck(dock.BeginSlide(dock.Outside(), true) && dock.slide.HasAnimatedProperties, "No outgoing animation clock.");
                    dock.OnDragStarted();
                    SmokeCheck(dock.slide == null && visual.RenderTransform == transform && testWindow.IsVisible && WindowBounds(testWindow) == actual, "Interrupting retraction displaced the owner or lost its transform.");
                    SmokeCheck(dock.BeginSlide(dock.Outside(), false), "No incoming animation.");
                    dock.HideToTray(); dock.Reveal();
                    SmokeCheck(dock.slide == null && visual.RenderTransform == transform && !dock.IsCollapsed && WindowBounds(testWindow) == actual, "Tray round trip during animation lost the expanded window.");
                }
                // A genuine out-of-work-area drag must be evaluated before the
                // main window's generic screen clamp. Keep the target monitor
                // deterministic if the pointer is on the other side of a seam.
                Rect target = dock.workArea;
                DockOptions drag = dock.Options; drag.SnapPercent = 5; drag.Edge = "none"; drag.Top = false; drag.Right = false;
                dock.ApplyOptions(drag);
                Matrix fromPixels = ToDevice(testWindow); fromPixels.Invert();
                Point release = fromPixels.Transform(new Point(target.Left + Math.Floor(target.Width * 0.025), target.Top + 15));
                testWindow.Left = release.X; testWindow.Top = release.Y;
                dock.ApplyDragTarget(WindowBounds(testWindow), dock.SavedScreen());
                SmokeCheck(dock.Options.Edge == "left" && Math.Abs(WindowBounds(testWindow).Left - target.Left) <= 1, "Near-edge drag did not snap flush.");
                release = fromPixels.Transform(new Point(target.Left - Math.Min(100, WindowBounds(testWindow).Width / 4), target.Top + 15));
                testWindow.Left = release.X; testWindow.Top = release.Y;
                dock.ApplyDragTarget(WindowBounds(testWindow), dock.SavedScreen());
                SmokeCheck(dock.Options.Edge == "left" && Math.Abs(WindowBounds(testWindow).Left - target.Left) <= 1, "Overhanging drag did not snap flush.");
                dock.Collapse();
                DockOptions disabled = dock.Options; disabled.Enabled = false; dock.ApplyOptions(disabled);
                SmokeCheck(testWindow.IsVisible && !dock.IsDocked && !dock.IsCollapsed && dock.HandleBounds.IsEmpty, "Disabling docking stranded a collapsed window.");
                DockOptions invalid = dock.Options; invalid.Enabled = true; invalid.Edge = "bottom"; dock.ApplyOptions(invalid);
                SmokeCheck(!dock.IsDocked && dock.Options.Edge == "none", "Bottom docking was accepted.");
                invalid.Edge = "right"; invalid.Right = true; dock.ApplyOptions(invalid); dock.Collapse(); dock.CancelDock();
                SmokeCheck(testWindow.IsVisible && !dock.IsDocked && dock.Options.Edge == "none", "Cancel docking failed to recover the window.");
                SmokeCheck(changed > 0 && !dock.IsUpdatingWindow, "Dock notifications/update guard did not settle.");
            }
            finally { if (dock != null) dock.Dispose(); if (testWindow != null) testWindow.Close(); }
        }
        static void SmokeCheck(bool condition, string message) { if (!condition) throw new Exception("Edge docking smoke: " + message); }

        [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
