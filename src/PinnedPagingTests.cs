using System;
using System.Collections.Generic;

namespace DeskTodo
{
    internal static class PinnedPagingTests
    {
        internal static void Run()
        {
            Check(PinnedPaging.BuildOffsets(100, 0, null, null, 14).Count == 1, "Empty list has extra pages.");
            Check(PinnedPaging.BuildOffsets(100, 100, null, null, 14).Count == 1, "Exact viewport has extra pages.");
            foreach (double invalid in new[] { 0.0, -1.0, 0.01, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
                Check(PinnedPaging.BuildOffsets(invalid, 10000, null, null, 14).Count == 1, "Unsettled viewport generated pages.");
            foreach (double invalid in new[] { -1.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue })
                Check(PinnedPaging.BuildOffsets(100, invalid, null, null, 14).Count == 1, "Invalid extent generated pages.");

            var exact = CheckRows(100, new[] { 50.0, 50, 50, 50, 50, 50 }, 14);
            Check(exact.Count == 3 && exact[1] == 100 && exact[2] == 200, "Exact row boundaries created spurious pages.");
            var mixed = CheckRows(100, new[] { 40.0, 40, 40, 60, 25, 25, 50 }, 14);
            Check(mixed[1] == 80 && mixed[2] == 180, "Short rows were not grouped at row boundaries.");
            var tall = CheckRows(100, new[] { 25.0, 360, 45 }, 15);
            Check(tall[1] == 25 && tall[2] == 110 && tall[tall.Count - 1] == 330, "Tall task was not split with overlap.");
            var singleTall = CheckRows(100, new[] { 350.0 }, 20);
            Check(singleTall.Count == 5 && singleTall[1] == 80 && singleTall[singleTall.Count - 1] == 250, "Single tall task lost its tail.");

            // A narrower window wraps the same titles into taller rows. Rebuild
            // from current geometry rather than reusing stale page offsets.
            var wide = CheckRows(150, new[] { 30.0, 30, 30, 30, 30, 30 }, 18);
            var narrow = CheckRows(150, new[] { 60.0, 90, 180, 60, 120, 60 }, 18);
            Check(narrow.Count > wide.Count && narrow[narrow.Count - 1] == 420, "Reflow did not change pages or reach final content.");

            var random = new Random(1635);
            for (int run = 0; run < 80; run++)
            {
                double[] heights = new double[40];
                for (int row = 0; row < heights.Length; row++) heights[row] = 16 + random.Next(500) + random.NextDouble();
                CheckRows(90 + random.Next(300), heights, 16);
            }
            var gaps = PinnedPaging.BuildOffsets(100, 500, new double[] { 30, 250, 490 }, new double[] { 50, 270, 500 }, 14);
            CheckCoverage(gaps, 100, 500);
            Check(PinnedPaging.PageAtOffset(exact, -5) == 0 && PinnedPaging.PageAtOffset(exact, 99) == 0 &&
                PinnedPaging.PageAtOffset(exact, 100) == 1 && PinnedPaging.PageAtOffset(exact, 199) == 1 &&
                PinnedPaging.PageAtOffset(exact, 999) == 2 && PinnedPaging.PageAtOffset(exact, double.NaN) == 0,
                "Offset-to-page lookup chose the wrong page.");
            Console.WriteLine("PASS pinned paging: row boundaries, tall rows, reflow, full coverage and invalid geometry.");
        }

        static List<double> CheckRows(double viewport, double[] heights, double overlap)
        {
            var tops = new List<double>(); var bottoms = new List<double>(); double extent = 0;
            foreach (double height in heights) { tops.Add(extent); extent += height; bottoms.Add(extent); }
            var pages = PinnedPaging.BuildOffsets(viewport, extent, tops, bottoms, overlap);
            CheckCoverage(pages, viewport, extent);
            // Every task that fits a viewport must be fully readable on at least
            // one page, including the final page which is clamped to the bottom.
            for (int row = 0; row < heights.Length; row++)
            {
                if (heights[row] > viewport) continue;
                bool whole = false;
                foreach (double offset in pages)
                    if (offset <= tops[row] + 0.001 && offset + viewport >= bottoms[row] - 0.001) whole = true;
                Check(whole, "A fitting task was clipped on every page: " + row);
            }
            return pages;
        }

        static void CheckCoverage(IList<double> pages, double viewport, double extent)
        {
            Check(pages.Count > 0 && pages[0] == 0, "Missing first page.");
            double maximum = Math.Max(0, extent - viewport);
            Check(Math.Abs(pages[pages.Count - 1] - maximum) < 0.001, "Missing final page.");
            for (int i = 1; i < pages.Count; i++)
                Check(pages[i] > pages[i - 1] && pages[i] - pages[i - 1] <= viewport + 0.001 && pages[i] <= maximum,
                    "Page offsets overlap backwards, skip content, or exceed scrolling range.");
        }

        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    }
}
