using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DeskTodo
{
    public sealed partial class CalendarWindow
    {
        static readonly Brush CalendarMuted = new SolidColorBrush(Color.FromRgb(80, 105, 92));
        static readonly Brush CalendarAccent = new SolidColorBrush(Color.FromRgb(49, 105, 78));
        static readonly Brush CalendarLine = new SolidColorBrush(Color.FromRgb(213, 227, 213));
        static readonly Brush CalendarFill = new SolidColorBrush(Color.FromRgb(226, 239, 225));

        List<CalendarEntry> DayRows(IList<TodoItem> tasks, IList<CalendarCompletion> completed, DateTime today)
        {
            // Put the recap after the daily plans. All jumps and pagination
            // use the same order, including links to deleted completions.
            return CalendarView.ForDate(tasks, completed, selected, today).OrderBy(e => e.Scope == "day" ? 0 : 1).ToList();
        }

        IList<CalendarEntry> BuildGroups(Grid root, IList<TodoItem> tasks, IList<CalendarCompletion> completed, DateTime today)
        {
            var above = new StackPanel();
            var below = new StackPanel();
            Grid.SetRow(above, 2); root.Children.Add(above);
            Grid.SetRow(below, 5); root.Children.Add(below);
            // Only a past period needs its original task membership, names and order.
            var history = selected.Year < today.Year || (selected.Year == today.Year && selected.Month < today.Month)
                ? store.History : (IList<TodoEvent>)new TodoEvent[0];
            IList<CalendarEntry> active = null;
            foreach (string scope in new[] { "day", "month", "year" })
            {
                IList<CalendarEntry> entries = scope == "day" ? DayRows(tasks, completed, today)
                    : CalendarView.ForPeriod(scope, selected, today, tasks, completed, history);
                var container = active == null ? above : below;
                container.Children.Add(GroupHeader(scope, entries, today));
                if (scope == group) active = entries;
            }
            return active;
        }

        Button GroupHeader(string scope, IList<CalendarEntry> entries, DateTime today)
        {
            bool open = group == scope;
            string title = scope == "day" ? selected.ToString("M 月 d 日", CultureInfo.InvariantCulture) + " · 日计划"
                : scope == "month" ? selected.Month + " 月计划" : selected.Year + " 年计划";
            int periodOrder = String.CompareOrdinal(TodoStore.Period(scope, selected), TodoStore.Period(scope, today));
            string mode = scope == "day" || periodOrder == 0 ? "" : periodOrder < 0 ? "往期只读" : "未来预览";
            int done = entries.Count(t => t.Scope == scope && t.CountsAsCompleted);
            int total = done + entries.Count(t => t.Scope == scope && t.CountsAsUnfinished);
            int earlier = entries.Count(t => t.Scope == scope && t.Kind == CalendarEntryKind.CompletedEarlier);
            if (earlier > 0) mode = "提前办结 " + earlier;
            var header = new Button
            {
                Tag = "group:" + scope, FontSize = 13, Margin = new Thickness(1, 2, 1, 1),
                Background = open ? CalendarFill : Brushes.White, Foreground = Foreground,
                BorderBrush = open ? CalendarAccent : CalendarLine,
                BorderThickness = open ? new Thickness(3, 0, 0, 0) : new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "frame");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new Thickness(9, 5, 10, 5));
            border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            template.VisualTree = border;
            foreach (DependencyProperty property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
            {
                var hover = new Trigger { Property = property, Value = true };
                hover.Setters.Add(new Setter(Border.BorderBrushProperty, CalendarAccent, "frame"));
                hover.Setters.Add(new Setter(Border.BackgroundProperty, CalendarFill, "frame"));
                template.Triggers.Add(hover);
            }
            header.Template = template;
            var line = new DockPanel { MinHeight = 19 };
            var arrow = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(open ? "M 0,2 L 4,6 L 8,2" : "M 1,0 L 5,4 L 1,8"),
                Stroke = CalendarAccent, StrokeThickness = 1.5, Width = 10, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            DockPanel.SetDock(arrow, Dock.Left); line.Children.Add(arrow);
            var count = new TextBlock { Text = total > 0 ? done + " / " + total : "—", Foreground = CalendarAccent, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(count, Dock.Right); line.Children.Add(count);
            var caption = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(caption, Dock.Left); line.Children.Add(caption);
            if (mode.Length != 0)
            {
                var hint = new TextBlock { Text = mode, FontSize = 11, Foreground = CalendarMuted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(hint, Dock.Left); line.Children.Add(hint);
            }
            var meter = new Grid { MaxWidth = 68, Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
            var meterSlot = new Grid();
            meterSlot.ColumnDefinitions.Add(new ColumnDefinition());
            meterSlot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82, GridUnitType.Star), MaxWidth = 82 });
            Grid.SetColumn(meter, 1); meterSlot.Children.Add(meter);
            meter.Children.Add(new Border { Background = CalendarLine, CornerRadius = new CornerRadius(2) });
            if (done > 0)
            {
                var fill = new Border { Background = CalendarAccent, CornerRadius = new CornerRadius(2),
                    RenderTransform = new ScaleTransform((double)done / total, 1) };
                meter.Children.Add(fill);
            }
            if (total == 0) meter.Visibility = Visibility.Hidden;
            line.Children.Add(meterSlot); header.Content = line;
            string label = title + "，已完成 " + done + "/" + total + (mode.Length == 0 ? "" : "，" + mode);
            AutomationProperties.SetName(header, label + (open ? "，已展开" : "，展开"));
            header.ToolTip = total == 0 ? title + " · " + (earlier > 0 ? mode : "暂无计划") : label;
            header.Click += delegate { ChangeGroup(scope); };
            return header;
        }

        void ChangeGroup(string next)
        {
            if (group == next && range == 0) return;
            int direction = next == "day" || (next == "month" && group == "year") ? -1 : 1;
            group = next; range = page = statusFilter = 0; highlightedId = null;
            RebuildSelection(); AnimateList(true, direction);
        }

        void RebuildSelection()
        {
            double offset = surface.VerticalOffset;
            Build(); UpdateLayout();
            surface.ScrollToVerticalOffset(offset); UpdateLayout();
            if (surface.ScrollableHeight > 0) taskViewport.BringIntoView();
        }

        string EmptyGroupLabel()
        {
            if (range != 0) return "此范围暂无待办";
            return group == "day" ? "当天暂无日计划" : group == "month" ? "该月暂无月计划" : "该年暂无年计划";
        }

        void AddDayInput(Panel footer)
        {
            var input = new DockPanel { Margin = new Thickness(0, 2, 0, 1) };
            var dateButton = CalendarUi.Button(CalendarUi.Day(selected) + " ▾", delegate
            {
                DateTime? date = ScheduledDateDialog.Pick(this, selected);
                if (date.HasValue) SelectDate(date.Value);
            });
            dateButton.FontSize = 12; dateButton.ToolTip = "更改新待办的计划日期";
            AutomationProperties.SetName(dateButton, "新建到 " + CalendarUi.Day(selected) + "，更改日期");
            DockPanel.SetDock(dateButton, Dock.Left); input.Children.Add(dateButton);
            var add = CalendarUi.Button("添加", AddTask); DockPanel.SetDock(add, Dock.Right); input.Children.Add(add);
            titleBox = new TextBox { Text = draft, MaxLength = 120, Padding = new Thickness(5), Margin = new Thickness(2), VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(titleBox, "新待办标题");
            titleBox.KeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; AddTask(); }
            };
            input.Children.Add(titleBox); footer.Children.Add(input);
        }

        void AddCompletionLink(Panel list, CalendarEntry entry)
        {
            var row = PeriodContainer(entry);
            var line = new DockPanel();
            var button = CalendarUi.Button(entry.IsDeleted ? "详情" : "查看计划", delegate
            {
                if (entry.IsDeleted) { Details(entry.Id, entry.Title); return; }
                DateTime today = DateTime.Today;
                var entries = CalendarView.ForPeriod(entry.Scope, selected, today, store.Tasks, store.CompletedHistory, store.History).ToList();
                int index = entries.FindIndex(item => item.Key == entry.Key);
                if (index < 0) { Details(entry.Id, entry.Title); return; }
                group = entry.Scope; statusFilter = 0; page = index / 30; highlightedId = entry.Id;
                RebuildSelection(); UpdateLayout();
                var target = FindPlanRow(entry.Id);
                if (target != null) taskViewport.ScrollToVerticalOffset(target.TranslatePoint(new Point(), (UIElement)taskViewport.Content).Y);
                AnimateList(true, 1);
            });
            button.FontSize = 12; DockPanel.SetDock(button, Dock.Right); line.Children.Add(button);
            var title = CalendarUi.Text((entry.Scope == "month" ? "月计划办结" : "年计划办结") + " · " + entry.Title
                + (entry.IsDeleted ? "（已删除）" : ""), Math.Max(12, textSize - 1));
            title.Foreground = CalendarMuted; title.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(title); row.Children.Add(line); list.Children.Add(row);
        }

        StackPanel PeriodContainer(CalendarEntry entry)
        {
            var row = new StackPanel { Tag = entry.Id, Margin = new Thickness(0, 1, 0, 1) };
            if (entry.Id == highlightedId) row.Background = CalendarFill;
            return row;
        }

        static bool MayChangePeriod(CalendarEntry entry, DateTime now)
        {
            return entry.Task != null && !entry.IsDeleted && entry.Period == TodoStore.Period(entry.Scope, now);
        }

        Button EntryOptions(CalendarEntry entry, bool canEdit)
        {
            var more = CalendarUi.Button(canEdit ? "更多" : "详情", null);
            more.FontSize = 12;
            if (canEdit)
            {
                var menu = new ContextMenu();
                var edit = new MenuItem { Header = "编辑标题" };
                edit.Click += delegate
                {
                    if (!taskViewport.IsAncestorOf(more)) return;
                    if (entry.Scope == "day" || MayChangePeriod(entry, DateTime.Now)) EditTitle(entry); else Build(true);
                };
                if (entry.Scope == "day" && !entry.IsCompleted)
                {
                    var reschedule = new MenuItem { Header = "改期" };
                    reschedule.Click += delegate
                    {
                        DateTime? day = ScheduledDateDialog.Pick(this, entry.PlannedDay.Value);
                        if (day.HasValue) Execute(delegate { store.Reschedule(entry.Id, day.Value, DateTime.Now); });
                    };
                    menu.Items.Add(reschedule);
                }
                var detail = new MenuItem { Header = "操作详情" };
                detail.Click += delegate { Details(entry.Id, entry.Title); };
                var remove = new MenuItem { Header = "永久删除", Foreground = Brushes.Firebrick };
                remove.Click += delegate { if (taskViewport.IsAncestorOf(more)) DeleteEntry(entry); };
                menu.Items.Add(edit); menu.Items.Add(detail); menu.Items.Add(new Separator()); menu.Items.Add(remove);
                more.ContextMenu = menu;
                more.Click += delegate { menu.PlacementTarget = more; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
            }
            else more.Click += delegate { Details(entry.Id, entry.Title); };
            AutomationProperties.SetName(more, more.Content + " · " + entry.Title);
            return more;
        }

        void AddPeriodRow(Panel list, CalendarEntry entry, DateTime today)
        {
            bool current = MayChangePeriod(entry, today);
            var row = PeriodContainer(entry);
            var line = new DockPanel { Margin = new Thickness(1, 2, 0, 2) };
            var more = EntryOptions(entry, current);
            DockPanel.SetDock(more, Dock.Right); line.Children.Add(more);
            string status = entry.IsCompleted && entry.Completion != null
                ? entry.Completion.CompletedAt.ToString("M 月 d 日完成", CultureInfo.InvariantCulture)
                : current ? "未完成" : String.CompareOrdinal(entry.Period, TodoStore.Period(entry.Scope, today)) > 0 ? "计划中" : "未完成";
            var when = CalendarUi.Text(status, 11); when.Foreground = CalendarMuted;
            when.VerticalAlignment = VerticalAlignment.Center; when.Margin = new Thickness(6, 0, 4, 0);
            DockPanel.SetDock(when, Dock.Right); line.Children.Add(when);
            var title = CalendarUi.Text(entry.Title, textSize);
            if (entry.IsCompleted) title.TextDecorations = TextDecorations.Strikethrough;
            var check = new CheckBox { Content = title, IsChecked = entry.IsCompleted, IsEnabled = current,
                Foreground = Foreground, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            title.Foreground = current ? Foreground : CalendarMuted;
            AutomationProperties.SetName(check, entry.Title + "，" + status);
            check.Click += delegate
            {
                DateTime now = DateTime.Now;
                if (!taskViewport.IsAncestorOf(check)) return;
                if (!MayChangePeriod(entry, now) || group != entry.Scope || entry.Period != TodoStore.Period(group, selected))
                { Build(true); return; }
                bool complete = check.IsChecked == true;
                if (!Execute(delegate { store.SetCompleted(entry.Id, complete, now); })) check.IsChecked = entry.IsCompleted;
            };
            line.Children.Add(check); row.Children.Add(line);
            row.Children.Add(new Border { Height = 1, Background = CalendarLine });
            list.Children.Add(row);
        }

        void DeleteEntry(CalendarEntry entry)
        {
            if (entry.Scope != "day" && !MayChangePeriod(entry, DateTime.Now)) { Build(true); return; }
            if (MessageBox.Show(this, "永久删除“" + entry.Title + "”？\n无法撤销，历史记录保留。", "删除待办",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            DateTime now = DateTime.Now;
            if (entry.Scope != "day" && !MayChangePeriod(entry, now)) { Build(true); return; }
            Execute(delegate { store.Delete(entry.Id, now); });
        }
    }
}
