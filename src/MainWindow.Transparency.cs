using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DeskTodo
{
    public sealed partial class MainWindow
    {
        ControlTemplate taskButtonTemplate, tabTemplate, entryTemplate;
        SolidColorBrush taskDivider, taskOutline, entryLine;

        void BuildListPalette()
        {
            taskDivider = new SolidColorBrush(((SolidColorBrush)divider).Color);
            taskOutline = new SolidColorBrush(((SolidColorBrush)outline).Color);
            entryLine = new SolidColorBrush(((SolidColorBrush)muted).Color);
            buttonTemplate = CreateButtonTemplate(false, false);
            taskButtonTemplate = CreateButtonTemplate(true, false);
            tabTemplate = CreateButtonTemplate(true, true);
            entryTemplate = CreateEntryTemplate();
            checkTemplate = null;
        }

        void UpdateListOpacity()
        {
            double opacity = settings.BackgroundOpacity;
            taskDivider.Opacity = taskOutline.Opacity = opacity;
            // A single line keeps the empty input discoverable on a busy desktop.
            entryLine.Opacity = 0.42 + 0.28 * opacity;
        }

        void UpdateTitleStyle()
        {
            bool tasks = view == "tasks";
            surface.BorderBrush = pinned ? Brushes.Transparent : tasks ? taskOutline : outline;
            foreach (UIElement element in ((Panel)titleBar).Children)
            {
                Button button = element as Button;
                if (button == null) continue;
                button.Template = tasks ? taskButtonTemplate : buttonTemplate;
                button.Background = tasks ? Brushes.Transparent : green;
            }
        }

        Button TaskButton(string title, Action action, bool tab = false)
        {
            var button = Btn(title, action);
            // A non-null transparent brush retains the entire pointer target.
            button.Background = Brushes.Transparent;
            button.Template = tab ? tabTemplate : taskButtonTemplate;
            return button;
        }

        static void AddState(ControlTemplate template, DependencyProperty state, string name, DependencyProperty property, object value)
        {
            var trigger = new Trigger { Property = state, Value = true };
            trigger.Setters.Add(new Setter(property, value, name));
            template.Triggers.Add(trigger);
        }

        ControlTemplate CreateButtonTemplate(bool clear, bool tab)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "buttonBorder");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            border.SetValue(Border.BorderBrushProperty, muted);
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            border.AppendChild(presenter);
            if (tab)
            {
                var grid = new FrameworkElementFactory(typeof(Grid));
                grid.AppendChild(border);
                var line = new FrameworkElementFactory(typeof(Border), "tabLine");
                line.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                line.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
                line.SetValue(FrameworkElement.WidthProperty, 22.0);
                line.SetValue(FrameworkElement.HeightProperty, 2.0);
                line.SetValue(Border.CornerRadiusProperty, new CornerRadius(1));
                line.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
                line.SetValue(UIElement.IsHitTestVisibleProperty, false);
                grid.AppendChild(line);
                template.VisualTree = grid;
            }
            else template.VisualTree = border;
            if (clear)
            {
                var tint = Blend(((SolidColorBrush)inputBackground).Color, ((SolidColorBrush)ink).Color, 0.22);
                AddState(template, UIElement.IsMouseOverProperty, "buttonBorder", Border.BackgroundProperty, new SolidColorBrush(tint) { Opacity = 0.32 });
                AddState(template, ButtonBase.IsPressedProperty, "buttonBorder", Border.BackgroundProperty, new SolidColorBrush(tint) { Opacity = 0.55 });
            }
            // Keep WPF's keyboard-only focus visual on the list. Clicking a tab
            // must not leave an outline behind or change its measured width.
            else AddState(template, UIElement.IsKeyboardFocusedProperty, "buttonBorder", Border.BorderThicknessProperty, new Thickness(1));
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabled);
            return template;
        }

        ControlTemplate CreateEntryTemplate()
        {
            var template = new ControlTemplate(typeof(TextBox));
            var border = new FrameworkElementFactory(typeof(Border), "entryBorder");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
            var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            host.SetValue(UIElement.FocusableProperty, false);
            border.AppendChild(host);
            template.VisualTree = border;
            var focusFill = new SolidColorBrush(((SolidColorBrush)inputBackground).Color) { Opacity = 0.80 };
            AddState(template, UIElement.IsKeyboardFocusWithinProperty, "entryBorder", Border.BackgroundProperty, focusFill);
            AddState(template, UIElement.IsKeyboardFocusWithinProperty, "entryBorder", Border.BorderBrushProperty, ink);
            return template;
        }

        void FadeListScrollBar()
        {
            // Keep the native thumb, track and hit area. Only this list fades.
            var style = new Style(typeof(ScrollBar));
            style.Setters.Add(new Setter(UIElement.OpacityProperty, 0.15 + 0.5 * settings.BackgroundOpacity));
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.9));
            style.Triggers.Add(hover);
            var drag = new Trigger { Property = UIElement.IsMouseCaptureWithinProperty, Value = true };
            drag.Setters.Add(new Setter(UIElement.OpacityProperty, 0.9));
            style.Triggers.Add(drag);
            taskScroll.Resources.Add(typeof(ScrollBar), style);
        }
    }
}
