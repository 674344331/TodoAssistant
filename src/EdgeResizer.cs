using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskTodo
{
    [Flags]
    internal enum ResizeEdges { Left = 1, Top = 2, Right = 4, Bottom = 8 }

    // The transparent center has no hit surface. Only the eight small handles
    // cover the window edge, and the entire layer is removed in pinned mode.
    internal sealed class EdgeResizer : IDisposable
    {
        readonly Window owner;
        readonly Func<Rect> workingArea;
        readonly Action started, completed;
        readonly Grid layer = new Grid();
        Thumb activeThumb;
        ResizeEdges activeEdges;
        Rect originalBounds;
        Point originalPointer;
        Matrix deviceToDip;
        bool enabled = true, disposed;

        public EdgeResizer(Window owner, Func<Rect> workingArea, Action started, Action completed)
        {
            if (owner == null) throw new ArgumentNullException("owner");
            if (workingArea == null) throw new ArgumentNullException("workingArea");
            this.owner = owner; this.workingArea = workingArea;
            this.started = started; this.completed = completed;
            AddHandle(ResizeEdges.Left, Cursors.SizeWE, HorizontalAlignment.Left, VerticalAlignment.Stretch, 6, double.NaN, new Thickness(0, 12, 0, 12));
            AddHandle(ResizeEdges.Right, Cursors.SizeWE, HorizontalAlignment.Right, VerticalAlignment.Stretch, 6, double.NaN, new Thickness(0, 12, 0, 12));
            AddHandle(ResizeEdges.Top, Cursors.SizeNS, HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, 6, new Thickness(12, 0, 12, 0));
            AddHandle(ResizeEdges.Bottom, Cursors.SizeNS, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 6, new Thickness(12, 0, 12, 0));
            AddHandle(ResizeEdges.Left | ResizeEdges.Top, Cursors.SizeNWSE, HorizontalAlignment.Left, VerticalAlignment.Top, 12, 12, new Thickness());
            AddHandle(ResizeEdges.Right | ResizeEdges.Top, Cursors.SizeNESW, HorizontalAlignment.Right, VerticalAlignment.Top, 12, 12, new Thickness());
            AddHandle(ResizeEdges.Left | ResizeEdges.Bottom, Cursors.SizeNESW, HorizontalAlignment.Left, VerticalAlignment.Bottom, 12, 12, new Thickness());
            AddHandle(ResizeEdges.Right | ResizeEdges.Bottom, Cursors.SizeNWSE, HorizontalAlignment.Right, VerticalAlignment.Bottom, 12, 12, new Thickness());
            owner.IsVisibleChanged += OwnerVisibilityChanged;
            owner.Closed += OwnerClosed;
        }

        public UIElement Layer { get { return layer; } }
        public bool IsResizing { get { return activeThumb != null; } }
        public bool Enabled
        {
            get { return enabled && !disposed; }
            set
            {
                if (disposed) return;
                enabled = value;
                if (!value) Cancel();
                layer.IsHitTestVisible = value;
                layer.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void AddHandle(ResizeEdges edges, Cursor cursor, HorizontalAlignment horizontal, VerticalAlignment vertical, double width, double height, Thickness margin)
        {
            var handle = new Thumb { Width = width, Height = height, Margin = margin, HorizontalAlignment = horizontal,
                VerticalAlignment = vertical, Cursor = cursor, Focusable = false, IsTabStop = false, Tag = edges };
            var template = new ControlTemplate(typeof(Thumb));
            var border = new FrameworkElementFactory(typeof(Border));
            // Nonzero alpha is needed for hit testing in the rounded corners of
            // an AllowsTransparency window; it is visually imperceptible.
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));
            template.VisualTree = border; handle.Template = template;
            System.Windows.Automation.AutomationProperties.SetName(handle, "调整窗口大小 " + edges);
            handle.DragStarted += Begin;
            handle.DragDelta += Move;
            handle.DragCompleted += End;
            layer.Children.Add(handle);
        }

        void Begin(object sender, DragStartedEventArgs e)
        {
            var handle = (Thumb)sender;
            if (!Enabled || !owner.IsVisible) { handle.CancelDrag(); return; }
            NativePoint pointer;
            if (!GetCursorPos(out pointer)) { handle.CancelDrag(); return; }
            var source = PresentationSource.FromVisual(owner);
            deviceToDip = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformFromDevice : Matrix.Identity;
            originalPointer = deviceToDip.Transform(new Point(pointer.X, pointer.Y));
            originalBounds = new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
            activeThumb = handle; activeEdges = (ResizeEdges)handle.Tag;
            e.Handled = true;
            if (started != null) started();
        }

        void Move(object sender, DragDeltaEventArgs e)
        {
            if (!Enabled || activeThumb != sender) return;
            NativePoint pointer;
            if (!GetCursorPos(out pointer)) return;
            Point position = deviceToDip.Transform(new Point(pointer.X, pointer.Y));
            Rect area = workingArea();
            Rect next = ComputeBounds(originalBounds, position.X - originalPointer.X, position.Y - originalPointer.Y, activeEdges,
                area, UserSettings.MinWindowWidth, UserSettings.MinWindowHeight, UserSettings.MaxWindowWidth, UserSettings.MaxWindowHeight);
            owner.MinWidth = Math.Min(UserSettings.MinWindowWidth, area.Width);
            owner.MinHeight = Math.Min(UserSettings.MinWindowHeight, area.Height);
            owner.Width = next.Width; owner.Height = next.Height;
            owner.Left = next.Left; owner.Top = next.Top;
            e.Handled = true;
        }

        void End(object sender, DragCompletedEventArgs e)
        {
            if (activeThumb != sender) return;
            activeThumb = null; e.Handled = true;
            // A canceled mouse capture keeps the last visible size, matching the
            // standard resize interaction and allowing the caller to persist it.
            if (completed != null && !disposed) completed();
        }

        void Cancel()
        {
            Thumb thumb = activeThumb;
            if (thumb == null) return;
            thumb.CancelDrag();
            // Normally CancelDrag synchronously raises DragCompleted. This also
            // handles disposal during an interrupted or synthetic drag safely.
            if (activeThumb == thumb)
            {
                activeThumb = null;
                if (completed != null && !disposed) completed();
            }
        }

        void OwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) { if (!owner.IsVisible) Cancel(); }
        void OwnerClosed(object sender, EventArgs e) { Dispose(); }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; Cancel(); layer.Visibility = Visibility.Collapsed;
            owner.IsVisibleChanged -= OwnerVisibilityChanged;
            owner.Closed -= OwnerClosed;
            foreach (Thumb handle in layer.Children) { handle.DragStarted -= Begin; handle.DragDelta -= Move; handle.DragCompleted -= End; }
        }

        internal static Rect ComputeBounds(Rect start, double dx, double dy, ResizeEdges edges, Rect bounds,
            double minWidth, double minHeight, double maxWidth, double maxHeight)
        {
            if (!ValidRect(start) || !ValidRect(bounds) || bounds.Width < 1 || bounds.Height < 1)
                throw new ArgumentException("Invalid resize geometry.");
            if ((edges & ~(ResizeEdges.Left | ResizeEdges.Right | ResizeEdges.Top | ResizeEdges.Bottom)) != 0 ||
                (edges & (ResizeEdges.Left | ResizeEdges.Right)) == (ResizeEdges.Left | ResizeEdges.Right) ||
                (edges & (ResizeEdges.Top | ResizeEdges.Bottom)) == (ResizeEdges.Top | ResizeEdges.Bottom))
                throw new ArgumentException("Opposite resize edges cannot be dragged together.", "edges");
            dx = Finite(dx) ? dx : 0; dy = Finite(dy) ? dy : 0;
            minWidth = Math.Min(bounds.Width, Math.Max(1, Finite(minWidth) ? minWidth : 1));
            minHeight = Math.Min(bounds.Height, Math.Max(1, Finite(minHeight) ? minHeight : 1));
            maxWidth = Math.Max(minWidth, Math.Min(bounds.Width, Finite(maxWidth) ? maxWidth : bounds.Width));
            maxHeight = Math.Max(minHeight, Math.Min(bounds.Height, Finite(maxHeight) ? maxHeight : bounds.Height));
            double width = Clamp(start.Width, minWidth, maxWidth), height = Clamp(start.Height, minHeight, maxHeight);
            double left = Clamp(start.Left, bounds.Left, bounds.Right - width), top = Clamp(start.Top, bounds.Top, bounds.Bottom - height);
            double right = left + width, bottom = top + height;
            if ((edges & ResizeEdges.Left) != 0)
                left = Clamp(left + dx, Math.Max(bounds.Left, right - maxWidth), right - minWidth);
            else if ((edges & ResizeEdges.Right) != 0)
                right = Clamp(right + dx, left + minWidth, Math.Min(bounds.Right, left + maxWidth));
            if ((edges & ResizeEdges.Top) != 0)
                top = Clamp(top + dy, Math.Max(bounds.Top, bottom - maxHeight), bottom - minHeight);
            else if ((edges & ResizeEdges.Bottom) != 0)
                bottom = Clamp(bottom + dy, top + minHeight, Math.Min(bounds.Bottom, top + maxHeight));
            return new Rect(left, top, right - left, bottom - top);
        }
        static double Clamp(double value, double min, double max) { return Math.Max(min, Math.Min(value, max)); }
        static bool ValidRect(Rect rect) { return !rect.IsEmpty && Finite(rect.Left) && Finite(rect.Top) && Finite(rect.Right) && Finite(rect.Bottom); }
        static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetCursorPos(out NativePoint point);
    }
}
