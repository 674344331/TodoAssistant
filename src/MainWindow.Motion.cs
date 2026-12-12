using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskTodo
{
    public sealed partial class MainWindow
    {
        // Only move the new content, never the title bar, resize edges or native pin.
        // Position, page offsets and click-through remain independent of the animation.
        void PlayTransition(FrameworkElement element, bool vertical, int direction)
        {
            MotionPreferences.Play(element, vertical, direction, settings.AnimationsEnabled && IsVisible);
        }

        void RunMotionSmokeTest()
        {
            bool previous = settings.AnimationsEnabled;
            try
            {
                settings.AnimationsEnabled = true;
                SelectScope("month"); SelectScope("year"); SelectScope("day");
                if (MotionPreferences.Allowed && !(taskStack.RenderTransform is TranslateTransform))
                    throw new Exception("Switching scopes did not start a motion on the list.");
                PlayTransition(taskStack, true, 1);
                PlayTransition(taskStack, true, -1);
                settings.AnimationsEnabled = false;
                PlayTransition(taskStack, false, 1);
                if (!taskStack.RenderTransform.Value.IsIdentity || taskStack.Opacity != 1 || scope != "day")
                    throw new Exception("Interrupting a page transition left stale motion or opacity.");
                settings.AnimationsEnabled = true;
                PlayTransition(taskStack, false, 1);
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
                timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
                timer.Start(); Dispatcher.PushFrame(frame);
                if (!taskStack.RenderTransform.Value.IsIdentity || taskStack.Opacity != 1)
                    throw new Exception("Page motion did not settle.");
            }
            finally { settings.AnimationsEnabled = previous; }
        }
    }
}
