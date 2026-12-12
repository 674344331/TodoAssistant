using System;
using System.Windows;

namespace DeskTodo
{
    internal static class EdgeDockTests
    {
        internal static void Run()
        {
            Rect work = new Rect(0, 0, 1366, 728);
            Size size = new Size(400, 500);
            Equal(EdgeDockGeometry.Expanded(work, size, "left", 0.5), new Rect(0, 114, 400, 500), "left dock");
            Equal(EdgeDockGeometry.Expanded(work, size, "right", 1), new Rect(966, 228, 400, 500), "right dock above taskbar");
            Equal(EdgeDockGeometry.Expanded(work, size, "top", 0.5), new Rect(483, 0, 400, 500), "top dock");
            Rect secondary = new Rect(-1920, -200, 1920, 1000);
            Equal(EdgeDockGeometry.Expanded(secondary, size, "left", 0.2), new Rect(-1920, -100, 400, 500), "negative monitor origin");
            Rect topTaskbar = new Rect(0, 48, 1920, 1032);
            Check(EdgeDockGeometry.Expanded(topTaskbar, size, "top", 0).Top == 48, "Top docking overlaps taskbar.");
            Rect narrow = new Rect(100, 100, 220, 160);
            Equal(EdgeDockGeometry.Expanded(narrow, size, "right", 1), narrow, "small monitor clamps whole window");
            Check(EdgeDockGeometry.Expanded(work, size, "left", double.NaN).Top == 114, "Invalid offset did not use midpoint.");
            bool rejectedBottom = false;
            try { EdgeDockGeometry.Expanded(work, size, "bottom", 0); }
            catch (ArgumentException) { rejectedBottom = true; }
            Check(rejectedBottom, "Bottom docking must not exist.");

            var options = new DockOptions { Enabled = true };
            Check(options.SnapPercent == 3 && options.Animations, "Default snap range or motion setting changed.");
            Rect screen = new Rect(0, 0, 1920, 1080);
            Check(EdgeDockGeometry.NearestEdge(new Rect(57, 90, 400, 500), screen, options) == "left", "Horizontal percentage did not use monitor width.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(58, 90, 400, 500), screen, options) == "none", "Horizontal percentage escaped its threshold.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(250, 32, 400, 500), screen, options) == "top", "Vertical percentage did not use monitor height.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(250, 33, 400, 500), screen, options) == "none", "Vertical percentage escaped its threshold.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(1463, 90, 400, 500), screen, options) == "right", "Right snap percentage failed.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(780, 788, 400, 500), screen, options) == "none", "Overhanging the bottom activated an unsupported edge.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(-180, 100, 400, 500), screen, options) == "left", "Deep left overhang did not snap.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(1850, 100, 400, 500), screen, options) == "right", "Deep right overhang did not snap.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(200, -100, 400, 500), screen, options) == "top", "Deep top overhang did not snap.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(-60, 2, 400, 500), screen, options) == "left", "A near corner displaced the crossed edge.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(-60, -100, 400, 500), screen, options) == "top", "Crossed corner did not prefer the deeper relative overhang.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(-1960, 30, 400, 500), secondary, options) == "left", "Negative desktop overhang did not snap.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(450, 30, 400, 500), topTaskbar, options) == "top", "Taskbar overhang did not snap.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(2200, 40, 400, 500), screen, options) == "none", "A different display triggered edge docking.");
            options.SnapPercent = 0;
            Check(EdgeDockGeometry.NearestEdge(new Rect(1, 100, 400, 500), screen, options) == "none", "Zero range still snapped with a gap.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(0, 100, 400, 500), screen, options) == "left", "Zero range refused a flush edge.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(1530, 100, 400, 500), screen, options) == "right", "Zero range incorrectly disabled overhang.");
            options.SnapPercent = 20;
            Check(EdgeDockGeometry.NearestEdge(new Rect(384, 300, 400, 500), screen, options) == "left", "Configured range ignored its exact threshold.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(385, 300, 400, 500), screen, options) == "none", "Configured range snapped outside its threshold.");
            options.Left = false;
            Check(EdgeDockGeometry.NearestEdge(new Rect(-101, 300, 400, 500), screen, options) == "none", "Crossing a disabled side unexpectedly snapped.");
            options.Left = true;
            options.SnapPercent = -1; options.Normalize();
            Check(options.SnapPercent == 0, "Configured range allowed a negative percentage.");
            options.SnapPercent = 35; options.Animations = false; options.Normalize();
            Check(options.SnapPercent == 20 && options.Copy().SnapPercent == 20 && !options.Copy().Animations, "Dock options copy or upper bound failed.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(10, 100, 400, 500), work, options, 12, 12) == "left", "Left snap tolerance.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(13, 100, 400, 500), work, options, 12, 12) == "none", "Far windows must not snap.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(956, 100, 400, 500), work, options, 12, 12) == "right", "Right snap tolerance.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(300, 8, 400, 500), work, options, 12, 12) == "top", "Top snap tolerance.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(300, 228, 400, 500), work, options, 12, 12) == "none", "Bottom edge unexpectedly snaps.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(0, -800, 400, 500), work, options, 12, 12) == "none", "Disconnected window falsely snapped.");
            options.Left = false;
            Check(EdgeDockGeometry.NearestEdge(new Rect(0, 100, 400, 500), work, options, 12, 12) == "none", "Disabled edge snapped.");
            options.Enabled = false;
            Check(EdgeDockGeometry.NearestEdge(new Rect(966, 0, 400, 500), work, options, 12, 12) == "none", "Disabled docking snapped.");
            options = new DockOptions { Enabled = true, Edge = "top" };
            Check(EdgeDockGeometry.NearestEdge(new Rect(0, 0, 400, 500), work, options, 12, 12) == "top", "Corner should preserve the selected equal-distance edge.");
            Check(EdgeDockGeometry.NearestEdge(new Rect(17, 100, 400, 500), work, options, 18, 18) == "left", "150 percent DPI snap tolerance.");

            foreach (string edge in new[] { "left", "right", "top" })
            foreach (double offset in new[] { 0.0, 0.25, 0.75, 1.0 })
            {
                Rect expanded = EdgeDockGeometry.Expanded(secondary, size, edge, offset);
                Check(secondary.Contains(expanded), "Expanded window leaves its own monitor.");
                Check(Math.Abs(EdgeDockGeometry.OffsetFor(expanded, secondary, edge) - offset) < 0.0001, "Offset does not survive restart/size reconstruction.");
                Rect handle = EdgeDockGeometry.Handle(expanded, secondary, edge, 12, 90);
                Check(secondary.Contains(handle), "Handle crosses monitor seam.");
                Check(edge == "top" ? handle.Height == 12 && handle.Width == 90 : handle.Width == 12 && handle.Height == 90, "DPI handle dimensions are wrong.");
            }
            Rect tiny = new Rect(-5, -5, 5, 5);
            Equal(EdgeDockGeometry.Handle(tiny, tiny, "right", 12, 90), tiny, "handle also fits tiny work area");
            Check(EdgeDockGeometry.Handle(new Rect(0, 0, 400, 500), work, "bottom", 8, 60).IsEmpty, "Bottom recovery handle unexpectedly exists.");

            options = new DockOptions { Enabled = true, Edge = "bottom", MonitorName = null,
                Offset = double.PositiveInfinity, OpenDelayMs = -1, CloseDelayMs = 0, HandleSize = 100 };
            options.Normalize();
            Check(options.Edge == "none" && options.MonitorName == "" && options.Offset == 0.5, "Invalid saved docking state not sanitized.");
            Check(options.OpenDelayMs == 0 && options.CloseDelayMs == 200 && options.HandleSize == 24, "Invalid timing/handle values not bounded.");
            DockOptions copy = options.Copy(); copy.Edge = "left";
            Check(options.Edge == "none", "Returned options must not alias mutable controller state.");

            var timing = new DockHoverTiming();
            timing.Reset(0, 0);
            Check(timing.Step(0, true, true, false, 250, 800) == 0, "Hover opened immediately.");
            Check(timing.Step(249, true, true, false, 250, 800) == 0, "Hover opened early.");
            Check(timing.Step(250, true, true, false, 250, 800) == 1, "Hover did not open after delay.");
            timing.Reset(1000, 0);
            timing.Step(1000, true, true, false, 250, 800);
            timing.Step(1100, true, false, false, 250, 800);
            Check(timing.Step(1300, true, true, false, 250, 800) == 0, "Separate hovers accumulated.");
            Check(timing.Step(1550, true, true, false, 250, 800) == 1, "Second continuous hover did not open.");
            timing.Reset(2000, 0);
            Check(timing.Step(2000, false, false, false, 250, 800) == 0, "Leave closed immediately.");
            Check(timing.Step(2799, false, false, false, 250, 800) == 0, "Leave closed early.");
            Check(timing.Step(2800, false, false, false, 250, 800) == -1, "Leave did not close after delay.");
            timing.Reset(3000, 0);
            timing.Step(3000, false, false, false, 250, 800);
            Check(timing.Step(3900, false, false, true, 250, 800) == 0, "Editing/menu should inhibit collapse.");
            Check(timing.Step(4000, false, false, false, 250, 800) == 0, "Paused time counted toward leave delay.");
            Check(timing.Step(4800, false, false, false, 250, 800) == -1, "Collapse did not resume after interaction.");
            timing.Reset(5000, 2000);
            timing.Step(5000, false, false, false, 250, 800);
            Check(timing.Step(6900, false, false, false, 250, 800) == 0, "Explicit reveal did not get grace period.");
            Check(timing.Step(7000, false, false, false, 250, 800) == 0, "Grace expired into immediate collapse.");
            Check(timing.Step(7800, false, false, false, 250, 800) == -1, "Grace did not restart normal hide delay.");
            timing.Reset(8000, 0); timing.Step(8000, false, false, false, 250, 800);
            Check(timing.Step(60000, false, false, false, 250, 800) == 0, "Resume from sleep collapsed unexpectedly.");
            Check(timing.Step(59000, false, false, false, 250, 800) == 0, "Clock rollback collapsed unexpectedly.");
        }
        static void Equal(Rect actual, Rect expected, string name)
        {
            Check(Math.Abs(actual.Left - expected.Left) < 0.001 && Math.Abs(actual.Top - expected.Top) < 0.001 &&
                Math.Abs(actual.Width - expected.Width) < 0.001 && Math.Abs(actual.Height - expected.Height) < 0.001, name + ": " + actual + " != " + expected);
        }
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    }
}
