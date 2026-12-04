using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskTodo
{
    // Framework ColorDialog only copies its native custom palette back on OK.
    // Preserve explicitly added swatches on Cancel too; the selected Color still
    // follows the usual OK/Cancel contract and is applied by the caller only on OK.
    internal class PersistentColorDialog : ColorDialog
    {
        const int InitializeDialog = 0x110, DestroyWindow = 0x2;
        IntPtr nativePalette;
        int[] savedPalette;

        public int[] SavedCustomColors
        {
            get
            {
                int[] palette = savedPalette ?? CustomColors;
                return palette == null ? null : (int[])palette.Clone();
            }
        }

        protected override bool RunDialog(IntPtr owner)
        {
            nativePalette = IntPtr.Zero; savedPalette = null;
            try { return base.RunDialog(owner); }
            finally { nativePalette = IntPtr.Zero; }
        }

        protected override IntPtr HookProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam)
        {
            if (message == InitializeDialog && lParam != IntPtr.Zero)
            {
                var data = (ChooseColorData)Marshal.PtrToStructure(lParam, typeof(ChooseColorData));
                if (data.Size == Marshal.SizeOf(typeof(ChooseColorData))) nativePalette = data.CustomColors;
            }
            else if (message == DestroyWindow && nativePalette != IntPtr.Zero)
            {
                // ChooseColor owns the buffer for the entire modal call. Read it
                // while the dialog is being destroyed, before RunDialog frees it.
                var palette = new int[16];
                Marshal.Copy(nativePalette, palette, 0, palette.Length);
                savedPalette = palette;
                nativePalette = IntPtr.Zero;
            }
            return base.HookProc(window, message, wParam, lParam);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ChooseColorData
        {
            internal int Size;
            internal IntPtr Owner, Instance;
            internal int Result;
            internal IntPtr CustomColors;
            internal int Flags;
            internal IntPtr CustomData, Hook, TemplateName;
        }
    }
}
