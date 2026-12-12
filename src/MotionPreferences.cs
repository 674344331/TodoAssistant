using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DeskTodo
{
    internal static class MotionPreferences
    {
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);

        internal static void Play(FrameworkElement element, bool vertical, int direction, bool enabled)
        {
            if (element == null) return;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.RenderTransform = Transform.Identity;
            if (!enabled || direction == 0 || !Allowed) return;
            var motion = new TranslateTransform();
            element.RenderTransform = motion;
            Duration duration = new Duration(TimeSpan.FromMilliseconds(vertical ? 150 : 175));
            var shift = new DoubleAnimation((vertical ? 16 : 22) * Math.Sign(direction), 0, duration)
                { DecelerationRatio = 0.85, FillBehavior = FillBehavior.Stop };
            var fade = new DoubleAnimation(0.50, 1, duration)
                { DecelerationRatio = 0.80, FillBehavior = FillBehavior.Stop };
            motion.BeginAnimation(vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty, shift);
            element.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        internal static bool Allowed
        {
            get
            {
                const uint GetClientAreaAnimation = 0x1042;
                int enabled;
                return SystemParametersInfo(GetClientAreaAnimation, 0, out enabled, 0) && enabled != 0;
            }
        }
    }
}
