using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace StickyCheck;

public partial class MainWindow : Window
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const int HotkeyId = 0x5343;
    private const string NoteDragFormat = "StickyCheck.NoteId";

    private readonly StickyNotesReader _reader = new();
    private readonly AppState _state;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly Dictionary<string, TodoRowView> _rows = new();
    private readonly List<string> _visibleNoteIds = new();
    private readonly bool _demoMode;
    private readonly bool _selfTest;

    private Snapshot _snapshot = new();
    private string _lastStamp = "";
    private TodoRowModel? _lastUndo;
    private IntPtr _hwnd = IntPtr.Zero;

    // 窗口拖动
    private Point _dragStart;
    private bool _dragCandidate;

    // 标签拖动
    private string? _dragNoteId;
    private Border? _dragCard;

    // 侧栏内联编辑
    private bool _creatingCategory;
    private string? _editingCategoryId;
    private TextBox? _activeEditor;

    private bool _stickyWasRunning;
    private bool _settingsOpen;

    public MainWindow(string[] args)
    {
        _state = StateStore.Load();
        _demoMode = args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
        _selfTest = args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));

        InitializeComponent();

        PositionWindow();
        Topmost = _state.Pinned;
        Loaded += OnLoaded;

        _timer.Tick += (_, __) =>
        {
            if (IsEditing) return;
            Reload(force: false);
            CheckStickyNotesStart();
        };
        _toastTimer.Tick += (_, __) => HideToast();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_activeEditor != null) { _activeEditor = null; _creatingCategory = false; _editingCategoryId = null; Render(); }
            else if (_settingsOpen) CloseSettings();
            else Hide();
            e.Handled = true;
        };

        SettingsPanel.MouseLeftButtonDown += (_, e) => e.Handled = true;
    }

    private bool IsEditing => _creatingCategory || _editingCategoryId != null || _activeEditor != null;

    private void PositionWindow()
    {
        var work = SystemParameters.WorkArea;
        bool onScreen = _state.HasPosition
                        && _state.Left + Width > work.Left + 60
                        && _state.Left < work.Right - 60
                        && _state.Top >= work.Top - 20
                        && _state.Top < work.Bottom - 80;

        if (onScreen)
        {
            Left = _state.Left;
            Top = _state.Top;
        }
        else
        {
            Left = work.Right - Width - 16;
            Top = work.Bottom - Height - 16;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SyncStartupEntries();
        Reload(force: true);
        _timer.Start();
        _stickyWasRunning = StickyNotesRunning();

        if (_demoMode)
        {
            var demo = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            demo.Tick += (_, __) =>
            {
                var row = _rows.Values.FirstOrDefault();
                row?.PlayComplete(() => Render());
            };
            demo.Start();
        }

        if (_selfTest) RunSelfTest();
    }

    // ───────────────────────── 启动项 ─────────────────────────

    private void SyncStartupEntries()
    {
        // 便携 / 调试实例（自定义数据目录）不碰本机启动项
        if (StateStore.Portable) return;

        try
        {
            if (_state.FollowSticky) StartupReg.Enable(StartupReg.WatchValueName, " --watch");
            else StartupReg.Disable(StartupReg.WatchValueName);

            if (_state.StartAtLogon) StartupReg.Enable(StartupReg.GuiValueName, "");
            else StartupReg.Disable(StartupReg.GuiValueName);
        }
        catch (Exception ex) { StateStore.Log("sync startup", ex); }
    }

    private static bool StickyNotesRunning()
    {
        try { return Process.GetProcessesByName("Microsoft.Notes").Length > 0; }
        catch { return false; }
    }

    /// <summary>便签应用刚启动时，把窗口叫出来（窗口被 Esc 藏起来也能自动出现）。</summary>
    private void CheckStickyNotesStart()
    {
        bool running = StickyNotesRunning();
        bool justStarted = running && !_stickyWasRunning;
        _stickyWasRunning = running;
        if (!justStarted || !_state.FollowSticky) return;

        if (!IsVisible) Show();
        Activate();
        Topmost = _state.Pinned;
        ShowToast("Windows 便签已启动 · 清单已同步", allowUndo: false);
    }

    // ───────────────────────── 数据 ─────────────────────────

    private void Reload(bool force)
    {
        try
        {
            string stamp = _reader.Stamp();
            if (!force && stamp == _lastStamp) return;
            _lastStamp = stamp;
            _snapshot = _reader.Read(_state.Done);
            PruneState();
            Render();
        }
        catch (Exception ex)
        {
            StateStore.Log("reload", ex);
            _snapshot = new Snapshot { Ok = false, Error = "读取便签时出错：" + ex.Message };
            Render();
        }
    }

    /// <summary>把持久化状态和当前便签对齐：新便签排到最前，消失的便签清出顺序/置顶/分类。</summary>
    private void SyncState()
    {
        var ids = _snapshot.Notes.Select(n => n.Id).ToHashSet();

        _state.Order.RemoveAll(id => !ids.Contains(id));
        foreach (var note in _snapshot.Notes)
        {
            if (!_state.Order.Contains(note.Id)) _state.Order.Insert(0, note.Id);
        }

        _state.PinnedNotes.RemoveAll(id => !ids.Contains(id));
        foreach (var key in _state.NoteCategory.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            _state.NoteCategory.Remove(key);
        }

        _state.Categories.RemoveAll(c => string.IsNullOrWhiteSpace(c.Name) || string.IsNullOrWhiteSpace(c.Id));
        if (_state.SelectedCategory.Length > 0 && !_state.Categories.Any(c => c.Id == _state.SelectedCategory))
        {
            _state.SelectedCategory = "";
        }

        if (_state.View != "done") _state.View = "todo";
    }

    /// <summary>清理已经不存在的便签留下的勾选记录（保留 30 天）。</summary>
    private void PruneState()
    {
        if (!_snapshot.Ok) return;
        var noteIds = new HashSet<string>(_snapshot.Notes.Select(n => n.Id));
        long cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 30L * 24 * 3600;
        var stale = _state.Done
            .Where(kv => !noteIds.Contains(kv.Key.Split('|')[0]) && kv.Value < cutoff)
            .Select(kv => kv.Key)
            .ToList();
        if (stale.Count == 0) return;
        foreach (var key in stale) _state.Done.Remove(key);
        StateStore.Save(_state);
    }

    /// <summary>置顶的排前面，其余按用户拖动顺序。</summary>
    private List<NoteCardModel> OrderedNotes()
    {
        var map = _snapshot.Notes.ToDictionary(n => n.Id);
        var ordered = new List<NoteCardModel>();
        foreach (var id in _state.Order)
        {
            if (map.TryGetValue(id, out var note)) ordered.Add(note);
        }
        foreach (var note in _snapshot.Notes)
        {
            if (!_state.Order.Contains(note.Id)) ordered.Add(note);
        }

        var pinned = new HashSet<string>(_state.PinnedNotes);
        return ordered.Where(n => pinned.Contains(n.Id))
                      .Concat(ordered.Where(n => !pinned.Contains(n.Id)))
                      .ToList();
    }

    private bool InCategory(NoteCardModel note, string categoryId)
        => string.IsNullOrEmpty(categoryId)
           || (_state.NoteCategory.TryGetValue(note.Id, out var c) && c == categoryId);

    private bool InSelectedCategory(string noteId)
        => string.IsNullOrEmpty(_state.SelectedCategory)
           || (_state.NoteCategory.TryGetValue(noteId, out var c) && c == _state.SelectedCategory);

    private string CategoryName(string id)
        => _state.Categories.FirstOrDefault(c => c.Id == id)?.Name ?? "";

    private int PendingCountIn(string categoryId)
        => OrderedNotes().Where(n => InCategory(n, categoryId)).Sum(n => n.Todos.Count(t => !t.Done));

    private int DoneCountIn(string categoryId)
        => OrderedNotes().Where(n => InCategory(n, categoryId)).Sum(n => n.Todos.Count(t => t.Done));

    // ───────────────────────── 渲染 ─────────────────────────

    private void Render(bool keepScroll = true)
    {
        double offset = keepScroll ? Scroller.VerticalOffset : 0;
        SyncState();
        _rows.Clear();
        ListPanel.Children.Clear();

        RenderTabs();
        RenderSidebar();

        if (_state.View == "done") RenderDoneView();
        else RenderTodoView();

        UpdateChrome();

        Dispatcher.BeginInvoke(new Action(() => Scroller.ScrollToVerticalOffset(offset)),
                               DispatcherPriority.Loaded);
    }

    private void RenderTabs()
    {
        TabBar.Children.Clear();
        TabBar.Children.Add(BuildTab("todo", "未完成", PendingCountIn(_state.SelectedCategory)));
        TabBar.Children.Add(BuildTab("done", "已完成", DoneCountIn(_state.SelectedCategory)));
    }

    private Border BuildTab(string view, string label, int count)
    {
        bool selected = _state.View == view;
        var text = Palette.Text($"{label} {count}", 11.5,
                                 selected ? Palette.InkSoft : Color.FromRgb(0x8B, 0x76, 0x39),
                                 selected ? FontWeights.SemiBold : FontWeights.Normal);
        var tab = new Border
        {
            Child = text,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(11, 4, 11, 4),
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand,
            Background = selected
                ? new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF))
                : Brushes.Transparent,
        };
        if (selected) tab.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xC7, 0xAC, 0x58));
        if (selected) tab.BorderThickness = new Thickness(1);

        var hover = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        tab.MouseEnter += (_, __) => { if (!selected) tab.Background = hover; };
        tab.MouseLeave += (_, __) => { if (!selected) tab.Background = Brushes.Transparent; };
        tab.MouseLeftButtonUp += (_, e) =>
        {
            if (_state.View != view)
            {
                _state.View = view;
                StateStore.Save(_state);
                Render(keepScroll: false);
            }
            e.Handled = true;
        };
        return tab;
    }

    private void RenderSidebar()
    {
        SidebarPanel.Children.Clear();

        int allCount = _state.View == "done" ? DoneCountIn("") : PendingCountIn("");
        var caption = Palette.Text("分类", 9, Color.FromRgb(0xA2, 0x83, 0x2A), FontWeights.SemiBold);
        caption.Margin = new Thickness(9, 2, 0, 3);
        SidebarPanel.Children.Add(caption);
        SidebarPanel.Children.Add(BuildSidebarItem("", "全部", allCount, true));

        foreach (var category in _state.Categories)
        {
            if (_editingCategoryId == category.Id)
            {
                var editor = CreateInlineEditor(category.Name, value =>
                {
                    _editingCategoryId = null;
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        category.Name = value;
                        StateStore.Save(_state);
                    }
                    Render();
                }, 64);
                var host = new Border { Padding = new Thickness(4, 1, 4, 1), Child = editor };
                SidebarPanel.Children.Add(host);
                continue;
            }

            SidebarPanel.Children.Add(BuildSidebarItem(category.Id, category.Name,
                _state.View == "done" ? DoneCountIn(category.Id) : PendingCountIn(category.Id), false));
        }

        if (_creatingCategory)
        {
            var editor = CreateInlineEditor("", value =>
            {
                _creatingCategory = false;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    var cat = new CategoryDef { Id = Guid.NewGuid().ToString("N")[..8], Name = value };
                    _state.Categories.Add(cat);
                    _state.SelectedCategory = cat.Id;
                    StateStore.Save(_state);
                }
                Render();
            }, 64);
            SidebarPanel.Children.Add(new Border { Padding = new Thickness(4, 1, 4, 1), Child = editor });
        }
        else
        {
            var add = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(4, 3, 4, 1),
                Cursor = Cursors.Hand,
                Child = Palette.Text("＋ 新分类", 10.5, Color.FromRgb(0x8B, 0x76, 0x39)),
            };
            var hover = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
            add.MouseEnter += (_, __) => add.Background = hover;
            add.MouseLeave += (_, __) => add.Background = Brushes.Transparent;
            add.MouseLeftButtonUp += (_, e) =>
            {
                _creatingCategory = true;
                Render();
                e.Handled = true;
            };
            SidebarPanel.Children.Add(add);
        }
    }

    private Border BuildSidebarItem(string categoryId, string name, int count, bool isAll)
    {
        bool selected = _state.SelectedCategory == categoryId;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = Palette.Text(name, 11.5,
                                 selected ? Palette.InkSoft : Color.FromRgb(0x6F, 0x5C, 0x2A),
                                 selected ? FontWeights.SemiBold : FontWeights.Normal);
        label.TextTrimming = TextTrimming.CharacterEllipsis;

        var badge = Palette.Text(count.ToString(), 9.5,
                                 selected ? Color.FromRgb(0x8B, 0x76, 0x39) : Color.FromRgb(0xA5, 0x90, 0x52));
        badge.Margin = new Thickness(4, 0, 0, 0);
        badge.VerticalAlignment = VerticalAlignment.Center;

        Grid.SetColumn(label, 0);
        Grid.SetColumn(badge, 1);
        grid.Children.Add(label);
        grid.Children.Add(badge);

        var item = new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 6, 7, 6),
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = Cursors.Hand,
            Background = selected ? new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent,
            Tag = categoryId,
        };

        var hover = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
        var dropOn = new SolidColorBrush(Color.FromArgb(0x8C, 0x1E, 0x8A, 0x63));
        item.MouseEnter += (_, __) => { if (!selected) item.Background = hover; };
        item.MouseLeave += (_, __) => { if (!selected) item.Background = Brushes.Transparent; };

        item.MouseLeftButtonUp += (_, e) =>
        {
            if (_state.SelectedCategory != categoryId)
            {
                _state.SelectedCategory = categoryId;
                StateStore.Save(_state);
                Render(keepScroll: false);
            }
            e.Handled = true;
        };

        // 拖标签到这里 = 归到该分类（“全部”= 取消分类）
        item.AllowDrop = true;
        item.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(NoteDragFormat)) return;
            e.Effects = DragDropEffects.Move;
            item.Background = dropOn;
            e.Handled = true;
        };
        item.DragLeave += (_, __) => item.Background = selected
            ? new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))
            : Brushes.Transparent;
        item.Drop += (_, e) =>
        {
            if (!e.Data.GetDataPresent(NoteDragFormat)) return;
            string? noteId = e.Data.GetData(NoteDragFormat) as string;
            if (!string.IsNullOrEmpty(noteId)) AssignCategory(noteId, categoryId);
            e.Handled = true;
        };

        if (!isAll)
        {
            var menu = new ContextMenu();
            var rename = new MenuItem { Header = "重命名" };
            rename.Click += (_, __) => { _editingCategoryId = categoryId; Render(); };
            var delete = new MenuItem { Header = "删除分类" };
            delete.Click += (_, __) => DeleteCategory(categoryId);
            menu.Items.Add(rename);
            menu.Items.Add(delete);
            item.ContextMenu = menu;
        }

        return item;
    }

    private TextBox CreateInlineEditor(string initial, Action<string?> commit, double width)
    {
        var box = new TextBox
        {
            Text = initial,
            Width = width,
            FontSize = 11,
            FontFamily = Palette.UiFont,
            Padding = new Thickness(3, 2, 3, 2),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC7, 0xAC, 0x58)),
            BorderThickness = new Thickness(1),
            MaxLength = 14,
            Tag = "no-drag",
        };

        _activeEditor = box;
        bool finished = false;

        void Finish(string? value)
        {
            if (finished) return;
            finished = true;
            _activeEditor = null;
            commit(value);
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Finish(box.Text.Trim()); }
            else if (e.Key == Key.Escape) { e.Handled = true; Finish(null); }
        };
        box.LostKeyboardFocus += (_, __) => Finish(box.Text.Trim());
        box.Loaded += (_, __) => { box.Focus(); box.SelectAll(); };
        return box;
    }

    private void RenderTodoView()
    {
        _visibleNoteIds.Clear();
        bool any = false;

        foreach (var note in OrderedNotes())
        {
            if (!InCategory(note, _state.SelectedCategory)) continue;

            var rows = ActiveRows(note);
            if (rows.Count == 0)
            {
                if (note.Todos.Count > 0)
                {
                    ListPanel.Children.Add(BuildSettledCard(note));
                    _visibleNoteIds.Add(note.Id);
                    any = true;
                }
                continue;
            }

            ListPanel.Children.Add(BuildCard(note, rows));
            _visibleNoteIds.Add(note.Id);
            any = true;
        }

        if (!any) ListPanel.Children.Add(BuildEmptyCard());
    }

    private void RenderDoneView()
    {
        var items = _snapshot.AllTodos
            .Where(t => t.Done && InSelectedCategory(t.NoteId))
            .OrderByDescending(t => t.DoneAt)
            .ToList();

        if (items.Count == 0)
        {
            ListPanel.Children.Add(BuildEmptyDoneCard());
            return;
        }

        foreach (var group in items.GroupBy(t => t.NoteId))
        {
            var note = _snapshot.Notes.FirstOrDefault(n => n.Id == group.Key);
            string title = note?.Title ?? "便签";
            if (note != null && _state.NoteCategory.TryGetValue(note.Id, out var cid) && cid.Length > 0)
            {
                string catName = CategoryName(cid);
                if (catName.Length > 0) title += " · " + catName;
            }

            ListPanel.Children.Add(BuildDoneGroupHeader(title, group.Count()));
            foreach (var todo in group)
            {
                TodoRowView? view = null;
                view = new TodoRowView(todo, true, model =>
                {
                    if (_demoMode) return;
                    Restore(model);
                });
                _rows[todo.Key] = view;
                ListPanel.Children.Add(view);
            }
        }
    }

    private Border BuildDoneGroupHeader(string title, int count)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = Palette.Text(title, 11, Color.FromRgb(0x8E, 0x73, 0x25), FontWeights.SemiBold);
        var badge = Palette.Text($"{count} 项", 9.5, Color.FromRgb(0xA5, 0x8E, 0x50));
        Grid.SetColumn(label, 0);
        Grid.SetColumn(badge, 1);
        grid.Children.Add(label);
        grid.Children.Add(badge);

        return new Border
        {
            Child = grid,
            Margin = new Thickness(2, 9, 4, 2),
            Padding = new Thickness(0, 0, 0, 1),
        };
    }

    /// <summary>过滤掉已完成的行，以及下面已经没有未完成事项的章节标题。</summary>
    private static List<RowModel> ActiveRows(NoteCardModel note)
    {
        var groups = new List<List<RowModel>> { new() };
        foreach (var row in note.Rows)
        {
            if (row is HeaderRowModel && groups[^1].Count > 0) groups.Add(new List<RowModel>());
            groups[^1].Add(row);
        }

        var keep = new List<RowModel>();
        foreach (var group in groups)
        {
            bool hasActiveTodo = group.OfType<TodoRowModel>().Any(t => !t.Done);
            if (hasActiveTodo)
            {
                keep.AddRange(group.Where(r => r is not TodoRowModel t || !t.Done));
            }
            else if (group.All(r => r is DetailRowModel))
            {
                keep.AddRange(group);
            }
        }
        return keep;
    }

    // ───────────────────────── 卡片 ─────────────────────────

    private Border BuildCard(NoteCardModel note, List<RowModel> rows)
    {
        bool pinned = _state.PinnedNotes.Contains(note.Id);
        var stack = new StackPanel();

        var head = new Grid { Margin = new Thickness(0, 0, 2, 3), Background = Brushes.Transparent };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(2.5),
            Background = new SolidColorBrush(Palette.ThemeColor(note.Theme)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
            Opacity = 0.85,
        };

        var title = Palette.Text(note.Title, 12.5, Palette.InkSoft, FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.ToolTip = "拖动排序，或拖到左侧分类";

        Grid.SetColumn(dot, 0);
        Grid.SetColumn(title, 1);
        head.Children.Add(dot);
        head.Children.Add(title);

        int col = 2;
        if (BuildCategoryChip(note) is { } categoryChip)
        {
            Grid.SetColumn(categoryChip, col++);
            head.Children.Add(categoryChip);
        }

        var star = BuildPinStar(note, pinned);
        Grid.SetColumn(star, col++);
        head.Children.Add(star);

        if (note.Todos.Count > 0)
        {
            var count = Palette.Text($"{note.Todos.Count(t => t.Done)}/{note.Todos.Count}", 10, Palette.Muted);
            count.Margin = new Thickness(6, 0, 0, 0);
            count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, col);
            head.Children.Add(count);
        }

        stack.Children.Add(head);

        bool firstRow = true;
        foreach (var row in rows)
        {
            if (firstRow && row is HeaderRowModel firstHeader && firstHeader.Plain == note.Title)
            {
                firstRow = false;
                continue;
            }
            firstRow = false;

            switch (row)
            {
                case HeaderRowModel h:
                {
                    var label = Palette.Text(h.Plain, 11, Color.FromRgb(0xA2, 0x83, 0x2A), FontWeights.SemiBold);
                    label.Margin = new Thickness(1, 8, 0, 2);
                    label.TextWrapping = TextWrapping.Wrap;
                    label.TextTrimming = TextTrimming.None;
                    stack.Children.Add(label);
                    break;
                }
                case DetailRowModel d:
                {
                    var text = Palette.Text(d.Plain, 11.5, Color.FromRgb(0x9C, 0x8B, 0x5C));
                    text.Margin = new Thickness(27, 1, 2, 2);
                    text.TextWrapping = TextWrapping.Wrap;
                    text.TextTrimming = TextTrimming.None;
                    stack.Children.Add(text);
                    break;
                }
                case TodoRowModel t:
                {
                    TodoRowView? view = null;
                    view = new TodoRowView(t, false, model =>
                    {
                        if (_demoMode) { view!.PlayComplete(() => Render()); return; }
                        CompleteTodo(model, view!);
                    });
                    _rows[t.Key] = view;
                    stack.Children.Add(view);
                    break;
                }
            }
        }

        var card = new Border
        {
            Child = stack,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 8, 9, 6),
            Margin = new Thickness(0, 0, 0, 8),
            Background = new SolidColorBrush(Color.FromArgb(0x9E, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xC7, 0xAC, 0x58)),
            BorderThickness = new Thickness(1),
            Tag = note.Id,
        };

        if (pinned)
        {
            card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 0xD9, 0xA8, 0x2E));
            card.Background = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
        }

        // 拖动排序 / 拖到分类
        card.MouseLeftButtonDown += (_, e) =>
        {
            if (IsNoDrag(e.OriginalSource as DependencyObject)) return;
            _dragNoteId = note.Id;
            _dragCard = card;
            _dragStart = e.GetPosition(this);
            StateStore.Debug($"card down id={note.Id} at {_dragStart.X:F0},{_dragStart.Y:F0}");
        };
        card.MouseMove += (_, e) =>
        {
            if (_dragNoteId != note.Id || _dragCard != card) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _dragNoteId = null; _dragCard = null; return; }
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _dragStart.X) < 6 && Math.Abs(p.Y - _dragStart.Y) < 6) return;
            StartNoteDrag();
        };
        card.MouseLeftButtonUp += (_, __) => { _dragNoteId = null; _dragCard = null; };

        return card;
    }

    private UIElement? BuildCategoryChip(NoteCardModel note)
    {
        if (!_state.NoteCategory.TryGetValue(note.Id, out var cid) || string.IsNullOrEmpty(cid)) return null;
        string name = CategoryName(cid);
        if (name.Length == 0) return null;
        return new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)),
            Padding = new Thickness(4, 1, 4, 1),
            Margin = new Thickness(4, 0, 1, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Palette.Text(name, 9, Color.FromRgb(0x9A, 0x85, 0x4A)),
        };
    }

    private Border BuildPinStar(NoteCardModel note, bool pinned)
    {
        var star = Palette.Text(pinned ? "★" : "☆", 12,
                                pinned ? Color.FromRgb(0xE0, 0xA3, 0x2A) : Color.FromRgb(0xA8, 0x93, 0x55));
        star.HorizontalAlignment = HorizontalAlignment.Center;
        star.VerticalAlignment = VerticalAlignment.Center;

        var host = new Border
        {
            Child = star,
            Tag = "no-drag",
            Cursor = Cursors.Hand,
            Width = 18,
            Height = 16,
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = pinned ? "取消置顶" : "置顶（可以置顶多个）",
        };

        var hover = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
        host.MouseEnter += (_, __) => host.Background = hover;
        host.MouseLeave += (_, __) => host.Background = Brushes.Transparent;
        host.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            TogglePin(note.Id);
        };
        return host;
    }

    private Border BuildSettledCard(NoteCardModel note)
    {
        bool pinned = _state.PinnedNotes.Contains(note.Id);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var dot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(2.5),
            Background = new SolidColorBrush(Palette.ThemeColor(note.Theme)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
            Opacity = 0.65,
        };
        var title = Palette.Text(note.Title, 12, Palette.Muted, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 0, 8, 0);
        var done = Palette.Text($"全部 {note.Todos.Count} 项已勾完", 10.5, Color.FromRgb(0x9C, 0x8B, 0x5C));
        row.Children.Add(dot);
        row.Children.Add(title);
        row.Children.Add(done);
        if (pinned) row.Children.Add(Palette.Text(" ★", 11, Color.FromRgb(0xE0, 0xA3, 0x2A)));

        var card = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 7, 9, 7),
            Margin = new Thickness(0, 0, 0, 8),
            Background = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xC7, 0xAC, 0x58)),
            BorderThickness = new Thickness(1),
            Tag = note.Id,
        };

        card.MouseLeftButtonDown += (_, e) =>
        {
            if (IsNoDrag(e.OriginalSource as DependencyObject)) return;
            _dragNoteId = note.Id;
            _dragCard = card;
            _dragStart = e.GetPosition(this);
            StateStore.Debug($"card down id={note.Id} at {_dragStart.X:F0},{_dragStart.Y:F0}");
        };
        card.MouseMove += (_, e) =>
        {
            if (_dragNoteId != note.Id || _dragCard != card) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _dragNoteId = null; _dragCard = null; return; }
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _dragStart.X) < 6 && Math.Abs(p.Y - _dragStart.Y) < 6) return;
            StartNoteDrag();
        };
        card.MouseLeftButtonUp += (_, __) => { _dragNoteId = null; _dragCard = null; };

        return card;
    }

    private Border BuildEmptyCard()
    {
        bool inCategory = _state.SelectedCategory.Length > 0;
        string category = inCategory ? CategoryName(_state.SelectedCategory) : "";
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = inCategory ? $"「{category}」还没有标签" : "便签里还没有能勾选的事项",
            FontFamily = Palette.UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Palette.InkSoft),
            TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = inCategory
                ? "把右边的标签卡片拖到左边这个分类上，就能归类；拖到「全部」可以取消分类。"
                : "在 Windows 便签里用「1、」「2、」或「- 」开头写清单，勾选框会出现在这里。",
            FontFamily = Palette.UiFont,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Palette.Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            LineHeight = 19,
        });
        stack.Children.Add(new TextBlock
        {
            Text = inCategory ? "右键分类可以重命名或删除。" : "便签一改，这里 2 秒内自动更新。",
            FontFamily = Palette.UiFont,
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA5, 0x8E, 0x50)),
            Margin = new Thickness(0, 8, 0, 0),
        });
        return WrapCard(stack);
    }

    private Border BuildEmptyDoneCard()
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "还没有勾掉的待办",
            FontFamily = Palette.UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Palette.InkSoft),
        });
        stack.Children.Add(new TextBlock
        {
            Text = "勾掉的条目会留在这里，点一下就能放回「未完成」，方便反复使用。",
            FontFamily = Palette.UiFont,
            FontSize = 11,
            Foreground = new SolidColorBrush(Palette.Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            LineHeight = 18,
        });
        return WrapCard(stack);
    }

    private Border BuildMessageCard(string title, string body, bool showOpen)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = Palette.UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Palette.InkSoft),
        });
        stack.Children.Add(new TextBlock
        {
            Text = body,
            FontFamily = Palette.UiFont,
            FontSize = 11,
            Foreground = new SolidColorBrush(Palette.Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            LineHeight = 18,
        });

        if (showOpen)
        {
            var open = new Button
            {
                Content = "打开 Windows 便签",
                Margin = new Thickness(0, 10, 0, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                Style = (Style)FindResource("Pill"),
                Cursor = Cursors.Hand,
            };
            open.Click += (_, __) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe",
                        @"shell:AppsFolder\Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe!App")
                    { UseShellExecute = true });
                }
                catch (Exception ex) { StateStore.Log("open sticky notes", ex); }
            };
            stack.Children.Add(open);
        }

        return WrapCard(stack);
    }

    private static Border WrapCard(StackPanel stack) => new()
    {
        Child = stack,
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(13, 11, 11, 11),
        Margin = new Thickness(0, 2, 0, 8),
        Background = new SolidColorBrush(Color.FromArgb(0x9E, 0xFF, 0xFF, 0xFF)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xC7, 0xAC, 0x58)),
        BorderThickness = new Thickness(1),
    };

    // ───────────────────────── 排序 / 置顶 / 分类 ─────────────────────────

    private void TogglePin(string noteId)
    {
        if (_state.PinnedNotes.Contains(noteId)) _state.PinnedNotes.Remove(noteId);
        else _state.PinnedNotes.Add(noteId);
        StateStore.Save(_state);
        Render();
        ShowToast(_state.PinnedNotes.Contains(noteId) ? "已置顶" : "已取消置顶", allowUndo: false);
    }

    private void StartNoteDrag()
    {
        StateStore.Debug($"startdrag id={_dragNoteId ?? "-"}");
        if (_dragNoteId == null || _dragCard == null) return;
        string id = _dragNoteId;
        var card = _dragCard;
        _dragNoteId = null;
        _dragCard = null;
        try
        {
            DragDrop.DoDragDrop(card, new DataObject(NoteDragFormat, id), DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            StateStore.Log("drag", ex);
        }
        finally
        {
            HideDropIndicator();
        }
    }

    private List<Border> CardElements()
        => ListPanel.Children.OfType<Border>().Where(b => b.Tag is string).ToList();

    private int DropIndexAt(double y)
    {
        var cards = CardElements();
        double offset = Scroller.VerticalOffset;
        double viewport = Math.Max(Scroller.ViewportHeight, 120);
        int index = 0;

        foreach (var card in cards)
        {
            var top = card.TranslatePoint(new Point(0, 0), ListPanel).Y;
            var bottom = top + card.ActualHeight;

            // 超高的卡片用「可见部分」的中点判断，否则鼠标在屏幕下半屏也放不进去
            double visTop = Math.Max(top, offset);
            double visBottom = Math.Min(bottom, offset + viewport);
            double mid = visTop + Math.Max(0, visBottom - visTop) / 2;

            if (y > mid) index++;
            else break;
        }
        return index;
    }

    private void ShowDropIndicator(int index)
    {
        var cards = CardElements();
        if (cards.Count == 0) { DropLine.Visibility = Visibility.Collapsed; return; }

        int clamped = Math.Clamp(index, 0, cards.Count);
        var anchor = clamped < cards.Count ? cards[clamped] : cards[^1];
        var pos = anchor.TranslatePoint(new Point(0, 0), DropLayer);
        double y = clamped < cards.Count ? pos.Y : pos.Y + anchor.ActualHeight;

        DropLine.Width = Math.Max(60, anchor.ActualWidth);
        Canvas.SetLeft(DropLine, pos.X);
        Canvas.SetTop(DropLine, y - 1.5);
        DropLine.Visibility = Visibility.Visible;
    }

    private void HideDropIndicator() => DropLine.Visibility = Visibility.Collapsed;

    private void List_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(NoteDragFormat))
        {
            HideDropIndicator();
            return;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        var p = e.GetPosition(Scroller);
        if (p.Y < 36) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - 12);
        else if (p.Y > Scroller.ActualHeight - 36) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + 12);

        ShowDropIndicator(DropIndexAt(e.GetPosition(ListPanel).Y));
    }

    private void List_DragLeave(object sender, DragEventArgs e) => HideDropIndicator();

    private void List_Drop(object sender, DragEventArgs e)
    {
        HideDropIndicator();
        if (!e.Data.GetDataPresent(NoteDragFormat)) return;
        if (e.Data.GetData(NoteDragFormat) is not string noteId || noteId.Length == 0) return;
        int dropIndex = DropIndexAt(e.GetPosition(ListPanel).Y);
        StateStore.Debug($"drop id={noteId} index={dropIndex} listY={e.GetPosition(ListPanel).Y:F0}");
        ReorderNote(noteId, dropIndex);
        e.Handled = true;
    }

    private void ReorderNote(string noteId, int visualIndex)
    {
        if (_state.View != "todo") return;
        var visible = _visibleNoteIds;
        int pos = visible.IndexOf(noteId);
        if (pos < 0) return;

        bool pinned = _state.PinnedNotes.Contains(noteId);
        int pinnedCount = visible.Count(id => _state.PinnedNotes.Contains(id));

        visualIndex = pinned
            ? Math.Clamp(visualIndex, 0, Math.Max(0, pinnedCount - 1))
            : Math.Clamp(visualIndex, pinnedCount, visible.Count);

        if (visualIndex == pos || visualIndex == pos + 1)
        {
            Render();
            return;
        }

        var order = _state.Order;
        order.Remove(noteId);

        string? before = visualIndex < visible.Count ? visible[visualIndex] : null;
        if (before == noteId) before = null;

        if (before != null)
        {
            int at = order.IndexOf(before);
            if (at >= 0) order.Insert(at, noteId);
            else order.Add(noteId);
        }
        else
        {
            string? after = visualIndex > 0 ? visible[visualIndex - 1] : null;
            if (after != null && after != noteId && order.IndexOf(after) is int at && at >= 0)
                order.Insert(at + 1, noteId);
            else
                order.Add(noteId);
        }

        StateStore.Save(_state);
        Render();
    }

    private void AssignCategory(string noteId, string categoryId)
    {
        if (string.IsNullOrEmpty(categoryId)) _state.NoteCategory.Remove(noteId);
        else _state.NoteCategory[noteId] = categoryId;
        StateStore.Save(_state);
        Render();
        ShowToast(categoryId.Length == 0
            ? "已移回「全部」"
            : $"已归到「{CategoryName(categoryId)}」", allowUndo: false);
    }

    private void DeleteCategory(string categoryId)
    {
        _state.Categories.RemoveAll(c => c.Id == categoryId);
        foreach (var key in _state.NoteCategory.Where(kv => kv.Value == categoryId).Select(kv => kv.Key).ToList())
        {
            _state.NoteCategory.Remove(key);
        }
        if (_state.SelectedCategory == categoryId) _state.SelectedCategory = "";
        StateStore.Save(_state);
        Render();
        ShowToast("分类已删除，标签回到「全部」", allowUndo: false);
    }

    // ───────────────────────── 勾选 / 撤销 ─────────────────────────

    private void CompleteTodo(TodoRowModel todo, TodoRowView view)
    {
        view.IsHitTestVisible = false;
        view.PlayComplete(() =>
        {
            todo.Done = true;
            todo.DoneAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _state.Done[todo.Key] = todo.DoneAt;
            StateStore.Save(_state);
            Render();
            ShowUndoToast(todo);
        });
    }

    private void Restore(TodoRowModel todo)
    {
        todo.Done = false;
        todo.DoneAt = 0;
        _state.Done.Remove(todo.Key);
        _lastUndo = null;
        StateStore.Save(_state);
        HideToast();
        Render();
        ShowToast("已放回未完成：" + Shorten(todo.Plain, 14), allowUndo: false);
    }

    private void ShowUndoToast(TodoRowModel todo)
    {
        _lastUndo = todo;
        ShowToast("已划掉：" + Shorten(todo.Plain, 16), allowUndo: true);
    }

    private void ShowToast(string text, bool allowUndo)
    {
        ToastText.Text = text;
        UndoButton.Visibility = allowUndo ? Visibility.Visible : Visibility.Collapsed;
        ToastHost.Visibility = Visibility.Visible;
        ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));

        _toastTimer.Interval = TimeSpan.FromSeconds(allowUndo ? 5 : 2.4);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, __) =>
        {
            if (ToastHost.Opacity < 0.02) ToastHost.Visibility = Visibility.Collapsed;
        };
        ToastHost.BeginAnimation(OpacityProperty, fade);
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_lastUndo is not { } todo) { HideToast(); return; }
        todo.Done = false;
        todo.DoneAt = 0;
        _state.Done.Remove(todo.Key);
        StateStore.Save(_state);
        _lastUndo = null;
        HideToast();
        Render();
        if (_rows.TryGetValue(todo.Key, out var row))
        {
            row.PlayAppear();
            row.BringIntoView();
        }
    }

    private static string Shorten(string text, int max)
        => text.Length <= max ? text : text[..max] + "…";

    // ───────────────────────── 设置 ─────────────────────────

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsOpen) { CloseSettings(); return; }
        BuildSettings();
        SettingsLayer.Visibility = Visibility.Visible;
        _settingsOpen = true;
    }

    private void CloseSettings()
    {
        _settingsOpen = false;
        SettingsLayer.Visibility = Visibility.Collapsed;
    }

    private void SettingsLayer_Click(object sender, MouseButtonEventArgs e) => CloseSettings();

    private void BuildSettings()
    {
        SettingsStack.Children.Clear();
        SettingsStack.Children.Add(SectionLabel("窗口"));
        SettingsStack.Children.Add(ToggleRow("始终保持最前", _state.Pinned, on =>
        {
            Topmost = on;
            _state.Pinned = on;
            StateStore.Save(_state);
        }));

        SettingsStack.Children.Add(SectionLabel("启动"));
        SettingsStack.Children.Add(ToggleRow("随 Windows 便签自动启动", _state.FollowSticky, on =>
        {
            _state.FollowSticky = on;
            StateStore.Save(_state);
            SyncStartupEntries();
            ShowToast(on ? "已开启：便签启动时自动出现" : "已关闭自动启动", allowUndo: false);
        }));
        SettingsStack.Children.Add(ToggleRow("开机时也打开勾勾", _state.StartAtLogon, on =>
        {
            _state.StartAtLogon = on;
            StateStore.Save(_state);
            SyncStartupEntries();
        }));

        SettingsStack.Children.Add(new TextBlock
        {
            Text = "启动项写在本机用户注册表，可随时在这里关掉。",
            FontFamily = Palette.UiFont,
            FontSize = 9.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA5, 0x8E, 0x50)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(6, 6, 6, 2),
            LineHeight = 15,
        });
    }

    private TextBlock SectionLabel(string text)
    {
        var label = Palette.Text(text, 9.5, Color.FromRgb(0xA2, 0x83, 0x2A), FontWeights.SemiBold);
        label.Margin = new Thickness(6, 6, 6, 3);
        return label;
    }

    private Border ToggleRow(string label, bool on, Action<bool> apply)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = Palette.Text(label, 11.5, Palette.InkSoft);
        text.TextTrimming = TextTrimming.CharacterEllipsis;

        var track = new Border
        {
            Width = 30,
            Height = 16,
            CornerRadius = new CornerRadius(8),
            Background = on ? new SolidColorBrush(Palette.Accent) : new SolidColorBrush(Color.FromRgb(0xD8, 0xC8, 0x8E)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        track.Child = new Border
        {
            Width = 12,
            Height = 12,
            CornerRadius = new CornerRadius(6),
            Background = Brushes.White,
            HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(2, 0, 2, 0),
        };

        Grid.SetColumn(text, 0);
        Grid.SetColumn(track, 1);
        grid.Children.Add(text);
        grid.Children.Add(track);

        var row = new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6, 5, 6, 5),
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
        };
        var hover = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        row.MouseEnter += (_, __) => row.Background = hover;
        row.MouseLeave += (_, __) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            apply(!on);
            BuildSettings();
        };
        return row;
    }

    // ───────────────────────── 外壳 ─────────────────────────

    private void UpdateChrome()
    {
        if (!_snapshot.Ok)
        {
            SubtitleText.Text = "读取不到便签数据";
        }
        else
        {
            int total = _snapshot.TotalCount;
            int pending = _snapshot.TotalCount - _snapshot.DoneCount;
            SubtitleText.Text = total == 0
                ? $"已连上 Windows 便签 · {_snapshot.Notes.Count} 张便签"
                : $"Windows 便签 · {pending} 项待办 / 共 {total} 项";
        }

        double ratio = _snapshot.TotalCount == 0 ? 0 : (double)_snapshot.DoneCount / _snapshot.TotalCount;
        ProgressFill.Width = Math.Max(0, ProgressTrack.ActualWidth * ratio);
    }

    private void ProgressTrack_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateChrome();

    private void Refresh_Click(object sender, RoutedEventArgs e) => Reload(force: true);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // 窗口拖动：只有标题区、边距、页脚这些非列表区可以拖
    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        bool interactive = IsInteractive(e.OriginalSource as DependencyObject);
        StateStore.Debug($"window down interactive={interactive}");
        if (interactive) return;
        _dragCandidate = true;
        _dragStart = e.GetPosition(this);
    }

    private void Card_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragCandidate) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _dragCandidate = false; return; }

        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _dragStart.X) < 4 && Math.Abs(p.Y - _dragStart.Y) < 4) return;

        _dragCandidate = false;
        try { DragMove(); } catch { /* 忽略 */ }
    }

    private void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _dragCandidate = false;

    private bool IsInteractive(DependencyObject? source)
    {
        for (var d = source; d != null; d = ParentOf(d))
        {
            if (d is ButtonBase || d is Thumb || d is ScrollBar || d is TodoRowView || d is CheckCircle) return true;
            if (d is TextBox) return true;
            // 列表 / 侧栏区域内一律不拖动窗口，避免勾选、拖标签时误移动贴纸
            if (ReferenceEquals(d, Scroller) || ReferenceEquals(d, SidebarPanel)) return true;
        }
        return false;
    }

    private bool IsNoDrag(DependencyObject? source)
    {
        for (var d = source; d != null; d = ParentOf(d))
        {
            if (d is TodoRowView || d is ButtonBase || d is Thumb) return true;
            if (d is FrameworkElement fe && fe.Tag as string == "no-drag") return true;
            if (ReferenceEquals(d, Scroller)) return false;
        }
        return false;
    }

    /// <summary>文字点击时命中结果可能是 Run 这类 ContentElement，不能用 VisualTreeHelper。</summary>
    private static DependencyObject? ParentOf(DependencyObject d) => d switch
    {
        Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(d),
        ContentElement ce => ContentOperations.GetParent(ce) ?? (ce as FrameworkContentElement)?.Parent,
        _ => LogicalTreeHelper.GetParent(d),
    };

    // ───────────────────────── 热键 / 生命周期 ─────────────────────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)?.AddHook(Hook);
        RegisterHotKey(_hwnd, HotkeyId, ModControl | ModAlt, (uint)KeyInterop.VirtualKeyFromKey(Key.S));
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            ToggleVisibility();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            Show();
            Activate();
            Topmost = _state.Pinned;
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _state.HasPosition = true;
        _state.Left = Left;
        _state.Top = Top;
        _state.Pinned = Topmost;
        StateStore.Save(_state);

        if (_hwnd != IntPtr.Zero) UnregisterHotKey(_hwnd, HotkeyId);
        _timer.Stop();
        _toastTimer.Stop();

        base.OnClosing(e);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ───────────────────────── 自检 ─────────────────────────

    /// <summary>无鼠标自检：排序 / 置顶 / 分类 / 分页 / 恢复 / 启动项写入，结果写 selftest.log。</summary>
    private async void RunSelfTest()
    {
        var lines = new List<string>();
        string backup = "";
        try
        {
            backup = System.Text.Json.JsonSerializer.Serialize(_state);
            await Task.Delay(1000);

            var todo = _snapshot.AllTodos.FirstOrDefault(t => !t.Done);
            var notes = OrderedNotes();
            if (todo == null || notes.Count < 2)
            {
                lines.Add("FAIL 数据不足，无法测试");
            }
            else
            {
                // 1. 勾选 / 撤销
                var row = _rows[todo.Key];
                CompleteTodo(todo, row);
                await Task.Delay(1400);
                lines.Add($"勾选：done={todo.Done} 记录={_state.Done.ContainsKey(todo.Key)} 进度={_snapshot.DoneCount}/{_snapshot.TotalCount}");
                Undo_Click(this, new RoutedEventArgs());
                await Task.Delay(400);
                lines.Add($"撤销：done={todo.Done} 记录={_state.Done.ContainsKey(todo.Key)} 进度={_snapshot.DoneCount}/{_snapshot.TotalCount}");

                // 2. 置顶（多个）
                TogglePin(notes[0].Id);
                TogglePin(notes[1].Id);
                await Task.Delay(200);
                var ordered = OrderedNotes();
                lines.Add($"置顶：pinned={_state.PinnedNotes.Count} 前两张={ordered[0].Title} / {ordered[1].Title} 命中={ordered[0].Id == notes[0].Id && ordered[1].Id == notes[1].Id}");
                // 全部取消，便于测排序
                TogglePin(notes[0].Id);
                TogglePin(notes[1].Id);
                await Task.Delay(200);
                lines.Add($"取消置顶：pinned={_state.PinnedNotes.Count}");

                // 3. 排序：把当前最后一张移到最前
                var visible = new List<string>(_visibleNoteIds);
                string last = visible[^1];
                ReorderNote(last, 0);
                await Task.Delay(200);
                lines.Add($"排序：{last} 移到最前后第一张={_visibleNoteIds[0]} 命中={_visibleNoteIds[0] == last}");

                // 4. 分类：新建 → 归入 → 切页 → 改名 → 删除
                var cat = new CategoryDef { Id = "selftest", Name = "自检分类" };
                _state.Categories.Add(cat);
                AssignCategory(notes[0].Id, cat.Id);
                await Task.Delay(200);
                _state.SelectedCategory = cat.Id;
                Render();
                await Task.Delay(300);
                lines.Add($"分类：归属={_state.NoteCategory.GetValueOrDefault(notes[0].Id)} 页内卡片={_visibleNoteIds.Count} 含选中={_visibleNoteIds.Contains(notes[0].Id)}");
                cat.Name = "改名后";
                StateStore.Save(_state);
                Render();
                await Task.Delay(200);
                lines.Add($"改名：侧栏显示={SidebarPanel.Children.Count} 项，名称存在={_state.Categories.Any(c => c.Name == "改名后")}");
                _state.SelectedCategory = "";
                DeleteCategory(cat.Id);
                await Task.Delay(300);
                lines.Add($"删除分类：剩余={_state.Categories.Count} 归属清空={!_state.NoteCategory.ContainsKey(notes[0].Id)}");

                // 5. 分页
                _state.View = "done";
                Render(keepScroll: false);
                await Task.Delay(400);
                lines.Add($"已完成页：已勾条数={_snapshot.AllTodos.Count(t => t.Done)} 列表子项={ListPanel.Children.Count}");
                _state.View = "todo";
                Render(keepScroll: false);
                await Task.Delay(300);
                lines.Add($"未完成页：列表子项={ListPanel.Children.Count}");

                // 6. 启动项读写（用测试值，不碰真实项）
                try
                {
                    StartupReg.Enable("StickyCheckSelfTest", " --watch");
                    bool written = StartupReg.IsEnabled("StickyCheckSelfTest");
                    StartupReg.Disable("StickyCheckSelfTest");
                    bool removed = !StartupReg.IsEnabled("StickyCheckSelfTest");
                    lines.Add($"启动项：写入={written} 删除={removed}");
                }
                catch (Exception ex)
                {
                    lines.Add("启动项：写入失败 " + ex.Message);
                }

                lines.Add("OK");
            }
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION " + ex);
        }

        try
        {
            // 还原状态，别把自检数据留在用户配置里
            if (backup.Length > 0)
            {
                var restored = System.Text.Json.JsonSerializer.Deserialize<AppState>(backup);
                if (restored != null)
                {
                    _state.Order = restored.Order;
                    _state.PinnedNotes = restored.PinnedNotes;
                    _state.NoteCategory = restored.NoteCategory;
                    _state.Categories = restored.Categories;
                    _state.SelectedCategory = restored.SelectedCategory;
                    _state.View = restored.View;
                    _state.Done = restored.Done;
                    StateStore.Save(_state);
                }
            }

            Directory.CreateDirectory(StateStore.Dir);
            File.WriteAllLines(Path.Combine(StateStore.Dir, "selftest.log"), lines);
        }
        catch { /* 忽略 */ }

        Application.Current.Shutdown();
    }
}
