using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace DeskTodo
{
    public sealed partial class MainWindow
    {
        DateTime? newTaskDate;
        DateTime dateChosenOn;
        Button dateButton;
        EdgeDock edgeDock;
        ReminderScheduler reminderScheduler;
        ReminderBubble reminderBubble;
        System.Windows.Threading.DispatcherTimer dockTicker;
        bool windowDragging;
        bool reminderOpenPending;
        string reminderWarning;

        string PlannedDateLabel()
        {
            DateTime value = newTaskDate ?? DateTime.Today;
            return "日期：" + (value == DateTime.Today ? "今天" : value == DateTime.Today.AddDays(1) ? "明天" : value.ToString("yyyy-MM-dd"));
        }
        void ChooseNewTaskDate()
        {
            dialogOpen = true;
            try
            {
                DateTime? date = ScheduledDateDialog.Pick(this, newTaskDate ?? DateTime.Today);
                if (date.HasValue)
                {
                    dateChosenOn = DateTime.Today;
                    newTaskDate = date.Value == dateChosenOn ? (DateTime?)null : date;
                    if (dateButton != null) dateButton.Content = PlannedDateLabel();
                }
            }
            finally { dialogOpen = false; ResetRotation(); }
        }
        void ChooseTaskDate(TodoItem item)
        {
            dialogOpen = true;
            try { DateTime? value = ScheduledDateDialog.Pick(this, TodoStore.ScheduledDay(item)); if (value.HasValue) RescheduleTask(item, value.Value); }
            finally { dialogOpen = false; ResetRotation(); }
        }
        void RescheduleTask(TodoItem item, DateTime date)
        {
            try { store.Reschedule(item.Id, date, DateTime.Now); RefreshTasks(); NotifyBriefly("已改期到 " + date.ToString("yyyy-MM-dd")); }
            catch (Exception error) { Failure(error); }
        }
        void ShowCalendar()
        {
            if (FocusOpenDialog()) return;
            CaptureDraft(); dialogOpen = true;
            try
            {
                var calendar = new CalendarWindow(store, settings, delegate
                {
                    if (view == "tasks") RefreshTasks();
                    else if (view == "history") BuildHistory();
                }) { Owner = this };
                calendar.ShowDialog();
            }
            catch (Exception error) { Failure(error); }
            finally { dialogOpen = false; ResetRotation(); }
        }
        bool InteractionBusy()
        {
            return ReminderBusy() || view != "tasks" || (!pinned && entry != null && !Compat.IsNullOrWhiteSpace(entry.Text));
        }
        // A draft or an open settings page keeps the window expanded. Neither
        // should silence reminders indefinitely when the user has stopped typing.
        bool ReminderBusy()
        {
            return ReminderNavigationBlocked()
                || (!pinned && view == "tasks" && entry != null && entry.IsKeyboardFocusWithin
                    && monotonic.Elapsed.TotalMilliseconds < keyboardPauseUntil);
        }
        bool ReminderNavigationBlocked()
        {
            return dialogOpen || contextMenuOpen || taskDragging || windowDragging || (edgeResizer != null && edgeResizer.IsResizing);
        }
        DockOptions DockPreferences()
        {
            return new DockOptions { Enabled = settings.DockEnabled, Left = settings.DockLeft, Right = settings.DockRight, Top = settings.DockTop,
                OpenDelayMs = settings.DockOpenDelay, CloseDelayMs = settings.DockCloseDelay, HandleSize = settings.DockHandleSize,
                Edge = settings.DockEdge, MonitorName = settings.DockMonitor, Offset = settings.DockOffset,
                SnapPercent = settings.DockSnapPercent, Animations = settings.AnimationsEnabled };
        }
        ReminderOptions ReminderPreferences()
        {
            return new ReminderOptions { Enabled = settings.ReminderEnabled, Mode = settings.ReminderMode, Times = settings.ReminderTimes,
                StartTime = settings.ReminderStart, EndTime = settings.ReminderEnd, Channel = settings.ReminderChannel, BubbleSeconds = settings.ReminderBubbleSeconds };
        }
        void InitializeFeatures()
        {
            if (edgeDock == null)
            {
                edgeDock = new EdgeDock(this, DockPreferences(), InteractionBusy, DockStateChanged);
                edgeDock.MotionChanged = pinOverlay.SetDockAnimating;
            }
            if (reminderScheduler == null) reminderScheduler = new ReminderScheduler(store.DataDirectory, DateTime.Now);
            if (dockTicker == null)
            {
                dockTicker = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                dockTicker.Tick += delegate { if (!cleaned && initialized && edgeDock != null) edgeDock.Tick(); };
                dockTicker.Start();
            }
        }
        void DockStateChanged()
        {
            if (edgeDock == null || cleaned) return;
            DockOptions options = edgeDock.Options;
            if (view == "settings" && settingsPage == "dock" && cancelDockButton != null)
                cancelDockButton.IsEnabled = edgeDock.IsDocked;
            settings.DockEdge = options.Edge; settings.DockMonitor = options.MonitorName; settings.DockOffset = options.Offset;
            settings.Left = Left; settings.Top = Top; settings.WindowWidth = Width; settings.WindowHeight = Height;
            if (pinOverlay != null)
            {
                // Theme rebuilding while collapsed cannot attach the pin to
                // hidden controls. Reattach once the same pinned view expands.
                if (pinned && IsVisible && !pinOverlay.IsActive)
                {
                    try { UpdateLayout(); pinOverlay.Enter(compactPin, ink, System.Windows.Media.Brushes.Transparent); }
                    catch (Exception error) { pinOverlay.Exit(); pinned = false; BuildTasks(); Notify("固定展示恢复失败，已恢复编辑：" + error.Message); }
                }
                else pinOverlay.Sync();
            }
            nextPageAt = monotonic.Elapsed.TotalMilliseconds + settings.PageSeconds * 1000; ResetRotation(); QueueSave();
        }
        void ApplyDockPreferences()
        {
            if (edgeDock != null) edgeDock.ApplyOptions(DockPreferences());
            QueueSave();
        }
        void TickFeatures()
        {
            if (cleaned || !initialized) return;
            if (reminderOpenPending && !ReminderNavigationBlocked()) OpenReminderTasks();
            if (reminderScheduler != null && !smoke)
            {
                try
                {
                    var notice = reminderScheduler.Poll(DateTime.Now, ReminderPreferences(), IsVisible && ReminderBusy(), delegate { return store.Tasks; });
                    if (notice != null) ShowReminder(notice);
                    if (!String.IsNullOrEmpty(reminderScheduler.Warning) && reminderWarning != reminderScheduler.Warning)
                    { reminderWarning = reminderScheduler.Warning; Notify(reminderWarning); }
                }
                catch (Exception error) { if (reminderWarning != error.Message) { reminderWarning = error.Message; Notify("提醒暂不可用：" + error.Message); } }
            }
        }
        void CloseReminderBubble()
        {
            if (reminderBubble != null) { reminderBubble.Dispose(); reminderBubble = null; }
        }
        void OpenReminderTasks()
        {
            CloseReminderBubble();
            // A system banner may be clicked long after it was submitted.
            // Do not hide the owner of an editor, menu or calendar in use.
            reminderOpenPending = ReminderNavigationBlocked();
            if (reminderOpenPending || cleaned) return;
            Reveal(); SelectScope("day"); UpdateLayout();
            foreach (var row in taskStack.Children.OfType<Border>())
            {
                CheckBox check;
                if (!checks.TryGetValue((string)row.Tag, out check) || check.IsChecked == true) continue;
                taskScroll.ScrollToVerticalOffset(row.TranslatePoint(new Point(), taskStack).Y);
                break;
            }
        }
        void ShowReminder(ReminderNotice notice)
        {
            if (smoke) return;
            CloseReminderBubble();
            reminderBubble = ReminderDelivery.Show(notice, settings.ReminderChannel, settings.ReminderBubbleSeconds, tray, this,
                edgeDock != null && edgeDock.IsCollapsed ? edgeDock.HandleBounds : Rect.Empty,
                edgeDock != null ? edgeDock.Options.Edge : "none", OpenReminderTasks);
        }
        void TestReminder()
        {
            try
            {
                ShowReminder(ReminderScheduler.BuildNotice(DateTime.Now, store.Tasks, true));
                if (reminderBubble == null) NotifyBriefly("未看到系统通知？可切换至桌面气泡。");
                else Notify("");
            }
            catch (Exception error) { Notify("测试提醒失败：" + error.Message); }
        }
        void DisposeFeatures()
        {
            if (dockTicker != null) { dockTicker.Stop(); dockTicker = null; }
            CloseReminderBubble(); if (edgeDock != null) { edgeDock.Dispose(); edgeDock = null; }
        }
        void RunFeatureSmokeTest(string imagePath)
        {
            EdgeDock.RunSmoke();
            PinnedOverlay.RunDockMotionSmoke();
            ReminderBubble.RunSmoke();
            RunReminderSettingsSmokeTest(imagePath);
            RunMotionSmokeTest();
            RunSettingsNavigationSmokeTest(imagePath);
            SelectScope("day"); newTaskDate = DateTime.Today.AddDays(1); BuildTasks();
            entry.Text = "明天待办界面验证"; keyboardPauseUntil = 0;
            if (ReminderBusy() || !InteractionBusy()) throw new Exception("An idle draft suppressed reminders or allowed collapse.");
            dialogOpen = true;
            try
            {
                if (!ReminderBusy()) throw new Exception("Reminder should wait until the dialog closes.");
                OpenReminderTasks();
                if (!reminderOpenPending || entry.Text != "明天待办界面验证") throw new Exception("A delayed banner interrupted an open dialog.");
            }
            finally { dialogOpen = reminderOpenPending = false; }
            AddTask();
            var future = store.Tasks.Last();
            if (checks.ContainsKey(future.Id) || TodoStore.ScheduledDay(future) != DateTime.Today.AddDays(1)) throw new Exception("Future task entered today's list.");
            store.Reschedule(future.Id, DateTime.Today, DateTime.Now); RefreshTasks();
            if (!checks.ContainsKey(future.Id)) throw new Exception("Rescheduled task missing from today's list.");
            newTaskDate = null;
            RunCompletedTodaySmokeTest();
            RunHiddenPinnedThemeSmokeTest();
            bool oldRotation = settings.AutoRotate; settings.AutoRotate = true; windowDragging = true; nextRotation = -1;
            try { Tick(); if (scope != "day") throw new Exception("Title dragging did not pause tab rotation."); }
            finally { windowDragging = false; settings.AutoRotate = oldRotation; ResetRotation(); }
            var calendar = new CalendarWindow(store, settings, delegate { }) { Owner = this, Opacity = 0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            try { calendar.Show(); calendar.UpdateLayout(); calendar.RunSmokeTest(imagePath + ".calendar.png"); }
            finally { calendar.Close(); }
            var notice = ReminderScheduler.BuildNotice(DateTime.Now, store.Tasks, true);
            if (notice == null) throw new Exception("Reminder test notice missing.");
            ShowSettingsPage("reminders"); UpdateLayout();
            if (ReminderBusy() || !InteractionBusy()) throw new Exception("Settings must prevent docking collapse but allow scheduled reminders.");
            if (FindButtons(content).Count(button => Convert.ToString(button.Content) == "测试提醒") != 1) throw new Exception("Reminder settings missing.");
            if (FindButtons(content).Any(button => Convert.ToString(button.Content) == "下侧")) throw new Exception("Bottom docking must not be exposed.");
            if (FindButtons(content).Any(button => Convert.ToString(button.Content) == "查看未来待办")) throw new Exception("Redundant future-task settings entry remains.");
            BuildTasks();
            if (FindButtons(content).Any(button => Convert.ToString(button.Content) == "未来待办")) throw new Exception("Redundant future-task list entry remains.");
        }
        void RunCompletedTodaySmokeTest()
        {
            SelectScope("day");
            var overdue = store.Add("day", "今日办完的往期任务应保留", DateTime.Now.AddDays(-3));
            RefreshTasks();
            checks[overdue.Id].IsChecked = true;
            checks[overdue.Id].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            UpdateLayout();
            if (!checks.ContainsKey(overdue.Id) || checks[overdue.Id].IsChecked != true) throw new Exception("Completed carryover disappeared from today's UI.");
            var label = FindVisual<TextBlock>(taskStack).Single(t => t.Text == overdue.Title);
            if (label.TextDecorations == null || label.TextDecorations.Count == 0) throw new Exception("Completed carryover has no strikethrough.");
            SetPinned(true); UpdateLayout();
            if (!checks.ContainsKey(overdue.Id) || !pinOverlay.IsOwnerClickThrough) throw new Exception("Pinned view lost today's completed work.");
            SetPinned(false);
            checks[overdue.Id].IsChecked = false;
            checks[overdue.Id].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (!checks.ContainsKey(overdue.Id) || TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == overdue.Id), DateTime.Now)) throw new Exception("Inline undo for today's completed carryover failed.");
            var early = store.Add("day", "提前完成也属于今日办完", DateTime.Now, DateTime.Today.AddDays(5));
            store.SetCompleted(early.Id, true, DateTime.Now); RefreshTasks();
            if (!checks.ContainsKey(early.Id) || checks[early.Id].IsChecked != true) throw new Exception("Early-completed work missing from today's UI.");
            store.Delete(early.Id, DateTime.Now); store.Delete(overdue.Id, DateTime.Now); RefreshTasks();
        }
        void RunHiddenPinnedThemeSmokeTest()
        {
            string returnScope = scope; double returnHeight = Height, returnWidth = Width;
            var fixture = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 12; i++) fixture.Add(store.Add("year", "隐藏重建分页回归 " + i, DateTime.Now).Id);
            Width = 260; Height = 220; SelectScope("year"); SetPinned(true); UpdateLayout(); ConfigurePinnedPages();
            if (pageOffsets.Count < 2) throw new Exception("Hidden theme regression needs a multi-page fixture.");
            ScrollPinnedPage(-120);
            int oldPage = pinnedPage; string oldScope = scope;
            double oldPause = manualPagingUntil;
            Hide(); RestoreDefaultColors();
            if (!pinned || pinOverlay.IsActive) throw new Exception("Hidden palette rebuild attached a pin prematurely.");
            Show(); DockStateChanged(); UpdateLayout();
            if (!pinned || !pinOverlay.IsActive || !pinOverlay.IsOwnerClickThrough || scope != oldScope || pinnedPage != oldPage || manualPagingUntil != oldPause)
                throw new Exception("Expanding after hidden palette reset lost pinned mode, page or native click-through.");
            Hide(); RemoveBackground(); Show(); DockStateChanged(); UpdateLayout();
            if (!pinned || !pinOverlay.IsActive || !pinOverlay.IsOwnerClickThrough) throw new Exception("Expanding after hidden image removal lost the pin.");
            ScrollPinnedPage(120);
            if (pinnedPage != oldPage - 1) throw new Exception("Pin paging failed after restoring the hidden theme.");
            SetPinned(false); Width = returnWidth; Height = returnHeight;
            foreach (string id in fixture) store.Delete(id, DateTime.Now);
            SelectScope(returnScope);
        }
    }
}
