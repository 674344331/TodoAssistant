using System;
using System.Windows;

namespace DeskTodo
{
    internal static class EdgeResizerTests
    {
        internal static void Run()
        {
            Rect bounds = new Rect(0, 0, 1366, 728), start = new Rect(200, 100, 400, 500);
            Check(Resize(start, 50, 20, ResizeEdges.Right | ResizeEdges.Bottom, bounds), new Rect(200, 100, 450, 520), "right-bottom grow");
            Check(Resize(start, -50, -20, ResizeEdges.Left | ResizeEdges.Top, bounds), new Rect(150, 80, 450, 520), "left-top opposite corner");
            Check(Resize(start, 150, 350, ResizeEdges.Left | ResizeEdges.Top, bounds), new Rect(340, 380, 260, 220), "left-top minimum keeps bottom-right");
            Check(Resize(start, -1000, -1000, ResizeEdges.Right | ResizeEdges.Bottom, bounds), new Rect(200, 100, 260, 220), "right-bottom minimum keeps top-left");
            Check(Resize(start, -10000, -10000, ResizeEdges.Left | ResizeEdges.Top, bounds), new Rect(0, 0, 600, 600), "screen left/top clamp");
            Check(Resize(start, 10000, 10000, ResizeEdges.Right | ResizeEdges.Bottom, bounds), new Rect(200, 100, 900, 628), "maximum and screen bottom clamp");
            Check(Resize(start, 100, 100, ResizeEdges.Right, bounds), new Rect(200, 100, 500, 500), "edge ignores other axis");
            Check(Resize(start, 100, 100, ResizeEdges.Top, bounds), new Rect(200, 200, 400, 400), "top ignores horizontal movement");
            Check(Resize(start, 0, 0, ResizeEdges.Left, bounds), start, "no movement stable");

            Rect negative = new Rect(-1920, -200, 1920, 1000), secondary = new Rect(-1200, -100, 400, 500);
            Check(Resize(secondary, -100, -80, ResizeEdges.Left | ResizeEdges.Top, negative), new Rect(-1300, -180, 500, 580), "negative monitor coordinates");
            Rect small = new Rect(0, 0, 240, 180);
            Check(Resize(start, 20, 20, ResizeEdges.Right | ResizeEdges.Bottom, small), small, "work area below nominal minimum");
            Rect offscreen = new Rect(9000, 9000, 400, 500);
            Rect corrected = Resize(offscreen, 20, 20, ResizeEdges.Right | ResizeEdges.Bottom, bounds);
            Assert(bounds.Contains(corrected), "Disconnected monitor position was not corrected.");
            Check(Resize(start, double.NaN, double.PositiveInfinity, ResizeEdges.Right | ResizeEdges.Bottom, bounds), start, "invalid pointer deltas ignored");

            foreach (ResizeEdges edges in new[] { ResizeEdges.Left, ResizeEdges.Right, ResizeEdges.Top, ResizeEdges.Bottom,
                ResizeEdges.Left | ResizeEdges.Top, ResizeEdges.Left | ResizeEdges.Bottom, ResizeEdges.Right | ResizeEdges.Top, ResizeEdges.Right | ResizeEdges.Bottom })
            {
                foreach (double delta in new[] { -10000.0, -150, 0, 100, 10000 })
                {
                    Rect r = Resize(start, delta, delta, edges, bounds);
                    Assert(bounds.Contains(r) && r.Width >= 260 && r.Height >= 220 && r.Width <= 900 && r.Height <= 1000, "Geometry escaped bounds or limits.");
                    if ((edges & ResizeEdges.Left) != 0) Assert(r.Right == start.Right, "Left resize moved right edge.");
                    if ((edges & ResizeEdges.Top) != 0) Assert(r.Bottom == start.Bottom, "Top resize moved bottom edge.");
                }
            }
            Console.WriteLine("PASS edge resize: eight directions, anchored sides, min/max, work area, negative coordinates and invalid deltas.");
        }
        static Rect Resize(Rect start, double dx, double dy, ResizeEdges edges, Rect bounds) { return EdgeResizer.ComputeBounds(start, dx, dy, edges, bounds, 260, 220, 900, 1000); }
        static void Check(Rect actual, Rect expected, string name) { Assert(actual == expected, name + ": got " + actual + ", expected " + expected); }
        static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    }
}
