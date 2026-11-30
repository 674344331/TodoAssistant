using System;
using System.Collections.Generic;

namespace DeskTodo
{
    // Offsets are in ScrollViewer content coordinates (DIPs). Prefer complete
    // rows; a row taller than one viewport is shown in overlapping segments.
    internal static class PinnedPaging
    {
        const int MaximumPages = 100000;
        const double Tolerance = 0.0001;

        struct Row
        {
            internal double Top, Bottom;
            internal Row(double top, double bottom) { Top = top; Bottom = bottom; }
        }

        internal static List<double> BuildOffsets(double viewport, double extent,
            IList<double> rowTops, IList<double> rowBottoms, double overlap)
        {
            var pages = new List<double>(); pages.Add(0);
            // WPF can report zero/unsettled measurements during a rebuild. Do
            // not manufacture enormous page lists from unusable geometry.
            if (!Finite(viewport) || !Finite(extent) || viewport < 1 || extent <= viewport)
                return pages;
            if (extent / viewport > MaximumPages - 1) return pages;

            overlap = Finite(overlap) ? Math.Max(0, Math.Min(overlap, viewport / 2)) : 0;
            var rows = new List<Row>();
            if (rowTops != null && rowBottoms != null)
            {
                int count = Math.Min(rowTops.Count, rowBottoms.Count);
                for (int i = 0; i < count; i++)
                {
                    double top = rowTops[i], bottom = rowBottoms[i];
                    if (!Finite(top) || !Finite(bottom) || bottom <= top || bottom <= 0 || top >= extent) continue;
                    rows.Add(new Row(Math.Max(0, top), Math.Min(extent, bottom)));
                }
                rows.Sort(delegate(Row first, Row second) { return first.Top.CompareTo(second.Top); });
            }

            double maximum = extent - viewport, current = 0;
            int rowIndex = 0;
            while (current < maximum)
            {
                double edge = current + viewport;
                while (rowIndex < rows.Count && rows[rowIndex].Bottom <= edge + Tolerance) rowIndex++;
                double next = edge;
                if (rowIndex < rows.Count && rows[rowIndex].Top < edge)
                {
                    // Start the next page at the first incomplete row. Once a
                    // tall row already begins above the viewport, advance with
                    // a little overlap so a wrapped line cannot be skipped.
                    next = rows[rowIndex].Top > current + Tolerance
                        ? rows[rowIndex].Top : edge - overlap;
                }
                next = Math.Min(maximum, next);
                // Finite but absurd dimensions can still exhaust precision or
                // page budget. Treat these like unsettled geometry, not as a
                // jump to the bottom that would silently omit content.
                if (next <= current || pages.Count >= MaximumPages)
                    return new List<double>(new double[] { 0 });
                pages.Add(next);
                current = next;
            }
            return pages;
        }

        internal static int PageAtOffset(IList<double> pages, double offset)
        {
            if (pages == null || pages.Count == 0 || double.IsNaN(offset) || offset <= 0) return 0;
            if (double.IsPositiveInfinity(offset)) return pages.Count - 1;
            int low = 0, high = pages.Count - 1;
            while (low < high)
            {
                int middle = low + (high - low + 1) / 2;
                if (pages[middle] <= offset + Tolerance) low = middle;
                else high = middle - 1;
            }
            return low;
        }

        static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
    }
}
