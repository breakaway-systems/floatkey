using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using static FloatKey.NativeMethods;

namespace FloatKey.Settings;

/// <summary>
/// Touch-first settings in three tabs: Gestures (tap and the three swipes), Menu (the menu buttons) and Behaviour.
/// Gestures and menu buttons are rows showing what they send as key caps; tapping a row's chevron opens its editor,
/// one row at a time. A normal, activating window (text fields need focus and the touch keyboard). Save writes
/// config.json and applies live.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private const int HoldMin = 150, HoldMax = 1500, HoldStep = 50;
    private const int SizeMin = 56, SizeMax = 160, SizeStep = 4;

    private readonly AppConfig _working;
    private readonly Func<AppConfig, string?> _save;
    private readonly IntPtr _anchor;

    // Tabs
    private readonly RadioButton[] _tabs;
    private readonly ScrollViewer[] _pages = new ScrollViewer[3];
    private const int GesturesTab = 0, MenuTab = 1, BehaviourTab = 2;

    // Gestures
    private readonly ActionEditor _tapEditor = new();
    private readonly ExpandRow _tapRow;
    private readonly List<SwipeRow> _swipeRows = new();
    private readonly RadioButton[] _previewEdges;
    private readonly TextBlock _dockedNote;
    private readonly CheckBox _swipeRepeat;

    // Menu
    private readonly List<SlotRow> _rows = new();
    private readonly StackPanel _slotPanel = new();
    private readonly FrameworkElement _slotCard;
    private readonly Button _addButton;
    private readonly TextBlock _slotCount;
    private SlotRow? _dragRow;
    private int? _dragTouch;

    // Behaviour
    private readonly RadioButton[] _placement;
    private readonly TextBlock _bottomNote;
    private readonly TextBlock _holdValue, _sizeValue;
    private readonly CheckBox _showGear, _startup, _hideKeyboard;
    private int _holdDelay;
    private double _buttonSize;
    private readonly StartupRegistration.State _startupState;
    private readonly bool _keyboardHidden;

    private readonly Banner _summary = new();
    private readonly List<ExpandRow> _openable = new();

    private static readonly DockEdge[] Edges = { DockEdge.Left, DockEdge.Top, DockEdge.Right, DockEdge.Bottom };

    public SettingsWindow(AppConfig working, string? loadError, IntPtr anchor, Func<AppConfig, string?> save)
    {
        _working = working;
        _save = save;
        _anchor = anchor;

        Title = "FloatKey settings";
        Width = 600;
        Height = 820;
        MinWidth = 560;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = true;
        SetResourceReference(BackgroundProperty, "FK.Brush.Surface");
        SetResourceReference(ForegroundProperty, "FK.Brush.Ink");
        SetResourceReference(FontFamilyProperty, "FK.Font.Family");
        SetResourceReference(FontSizeProperty, "FK.Font.BodySize");
        // Stop the whole window from bouncing when a touch pan hits the end of a list.
        ManipulationBoundaryFeedback += (_, e) => e.Handled = true;

        var dock = working.Position?.Dock ?? DockEdge.Right;

        // ---------------------------------------------------------------- top: tabs
        var (tabTrack, tabs) = Ui.Segmented("Settings sections", true, "Gestures", "Menu", "Behaviour");
        _tabs = tabs;
        var top = new StackPanel { Margin = new Thickness(24, 12, 24, 8) };
        top.Children.Add(tabTrack);
        if (loadError != null)
        {
            var banner = new Banner { Margin = new Thickness(0, 12, 0, 0) };
            banner.Show(loadError + " Saving here replaces the file with these settings.");
            top.Children.Add(banner);
        }

        // ---------------------------------------------------------------- Gestures
        var gestures = Page();
        gestures.Children.Add(Lede("What the button sends. The three swipes follow the button to any edge."));
        var gestureList = new StackPanel();

        _tapEditor.Load(working.Tap);
        var tapCaps = Ui.Keys(working.Tap);
        _tapRow = new ExpandRow("Tap", Ui.Glyph("FK.Icon.Tap", out _), tapCaps, new Border { Width = 52 }, _tapEditor, GesturesTab, OnRowOpened);
        _tapEditor.Changed += () => Ui.SetKeys(tapCaps, _tapEditor.Build());
        gestureList.Children.Add(_tapRow.Root);

        var swipes = working.Swipes ?? new SwipesConfig();
        foreach (var slot in new[] { SwipeSlot.UpOrLeft, SwipeSlot.Inward, SwipeSlot.DownOrRight })
        {
            gestureList.Children.Add(Ui.Divider());
            var row = new SwipeRow(slot, swipes.Get(slot), OnRowOpened);
            _swipeRows.Add(row);
            gestureList.Children.Add(row.Row.Root);
        }
        gestures.Children.Add(Ui.Card(gestureList));

        // Show swipes for: relabels the rows for another placement; the actions stay the same.
        var (previewTrack, previewEdges) = Ui.Segmented("Show swipes for this placement", false, "Left", "Top", "Right", "Bottom");
        _previewEdges = previewEdges;
        var previewRow = Ui.SettingRow("Show swipes for", "", previewTrack, out var dockedNote);
        _dockedNote = dockedNote!;
        for (int i = 0; i < Edges.Length; i++)
        {
            var edge = Edges[i];
            _previewEdges[i].Checked += (_, _) => { foreach (var r in _swipeRows) r.Relabel(edge); };
        }
        var previewCard = Ui.Card(previewRow);
        previewCard.Margin = new Thickness(0, 12, 0, 0);
        gestures.Children.Add(previewCard);

        _swipeRepeat = Ui.Toggle("Hold a swipe to repeat it");
        _swipeRepeat.IsChecked = working.SwipeRepeat;
        var repeatCard = Ui.Card(Ui.SettingRow("Hold a swipe to repeat it",
            "A Keys action repeats like a held key, at your keyboard's repeat delay and rate, until you let go. Text and Launch app fire once.",
            _swipeRepeat, out _));
        repeatCard.Margin = new Thickness(0, 12, 0, 0);
        gestures.Children.Add(repeatCard);

        // ---------------------------------------------------------------- Menu
        var menu = Page();
        menu.Children.Add(Lede("Hold the button to open the menu. These follow Arrows, Numbers and Keyboard, in order."));
        _slotCard = Ui.Card(_slotPanel);
        menu.Children.Add(_slotCard);
        _slotPanel.MouseMove += (_, e) => { if (_dragRow != null && _dragTouch == null && !FromTouch(e)) DragTo(e.GetPosition(_slotPanel).Y); };
        _slotPanel.MouseLeftButtonUp += (_, e) => { if (_dragRow != null && _dragTouch == null) EndDrag(); };
        _slotPanel.LostMouseCapture += (_, _) => { if (_dragRow != null && _dragTouch == null) EndDrag(); };
        _slotPanel.TouchMove += (_, e) => { if (e.TouchDevice.Id == _dragTouch) { DragTo(e.GetTouchPoint(_slotPanel).Position.Y); e.Handled = true; } };
        _slotPanel.TouchUp += (_, e) => { if (e.TouchDevice.Id == _dragTouch) { _slotPanel.ReleaseTouchCapture(e.TouchDevice); EndDrag(); e.Handled = true; } };
        _slotPanel.LostTouchCapture += (_, e) => { if (e.TouchDevice.Id == _dragTouch) EndDrag(); };

        _slotCount = Ui.Note("");
        _slotCount.VerticalAlignment = VerticalAlignment.Center;
        _addButton = Ui.Button("Add menu button", "FK.Button.SecondarySmall", (_, _) => AddSlot());
        var addRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0), MinHeight = 44 };
        DockPanel.SetDock(_addButton, Dock.Right);
        addRow.Children.Add(_addButton);
        addRow.Children.Add(_slotCount);
        menu.Children.Add(addRow);
        foreach (var slot in working.Slots ?? new List<SlotConfig?>())
            if (slot != null) AddRow(slot);
        RefreshSlots();

        // ---------------------------------------------------------------- Behaviour
        var behaviour = Page();

        behaviour.Children.Add(Ui.GroupTitle("Button", first: true));
        var buttonCard = new StackPanel();
        var placementBlock = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
        placementBlock.Children.Add(Ui.Title("Placement"));
        placementBlock.Children.Add(Ui.Note("Or hold the button until the menu appears, then drag it. It snaps to the left, top or right edge."));
        var (placementTrack, placement) = Ui.Segmented("Placement", true, "Left", "Top", "Right", "Bottom");
        _placement = placement;
        placementTrack.Margin = new Thickness(0, 8, 0, 0);
        placementBlock.Children.Add(placementTrack);
        _bottomNote = Ui.Note("Bottom sits just above the taskbar, where it is easy to hit by accident. Not recommended.");
        _bottomNote.Margin = new Thickness(0, 8, 0, 0);
        placementBlock.Children.Add(_bottomNote);
        buttonCard.Children.Add(placementBlock);
        buttonCard.Children.Add(Ui.Divider());
        _holdDelay = working.HoldDelayMs;
        _buttonSize = working.ButtonSize;
        buttonCard.Children.Add(Ui.SettingRow("Button size", null, Ui.Stepper("Button size",
            () => { _buttonSize = Math.Max(SizeMin, _buttonSize - SizeStep); RefreshSteppers(); },
            () => { _buttonSize = Math.Min(SizeMax, _buttonSize + SizeStep); RefreshSteppers(); }, out _sizeValue), out _));
        behaviour.Children.Add(Ui.Card(buttonCard));

        behaviour.Children.Add(Ui.GroupTitle("Menu", first: false));
        var menuCard = new StackPanel();
        menuCard.Children.Add(Ui.SettingRow("Hold to open the menu", null, Ui.Stepper("Hold to open the menu",
            () => { _holdDelay = Math.Max(HoldMin, _holdDelay - HoldStep); RefreshSteppers(); },
            () => { _holdDelay = Math.Min(HoldMax, _holdDelay + HoldStep); RefreshSteppers(); }, out _holdValue), out _));
        menuCard.Children.Add(Ui.Divider());
        _showGear = Ui.Toggle("Show Settings in the menu");
        _showGear.IsChecked = working.ShowSettingsInMenu;
        menuCard.Children.Add(Ui.SettingRow("Show Settings in the menu",
            "Adds a Settings target at the end of the menu. The tray menu always has Settings.", _showGear, out _));
        behaviour.Children.Add(Ui.Card(menuCard));
        RefreshSteppers();

        behaviour.Children.Add(Ui.GroupTitle("Windows", first: false));
        var windowsCard = new StackPanel();
        _startup = Ui.Toggle("Start FloatKey when you sign in");
        _startupState = StartupRegistration.Read(out string? registeredPath);
        _startup.IsChecked = _startupState != StartupRegistration.State.Off;
        string? startupNote = _startupState == StartupRegistration.State.OnOtherExe
            ? $"Windows starts a different copy at sign-in: {registeredPath}. Save with this on to start this copy instead."
            : null;
        windowsCard.Children.Add(Ui.SettingRow("Start FloatKey when you sign in", startupNote, _startup, out _));
        windowsCard.Children.Add(Ui.Divider());
        // The registry is the source of truth; config.json only remembers what to put back.
        _hideKeyboard = Ui.Toggle("Keep the touch keyboard hidden");
        _keyboardHidden = TouchKeyboard.IsHidden();
        _hideKeyboard.IsChecked = _keyboardHidden;
        windowsCard.Children.Add(Ui.SettingRow("Keep the touch keyboard hidden",
            "Show keyboard actions still open it. If it keeps appearing, sign out and back in.", _hideKeyboard, out _));
        behaviour.Children.Add(Ui.Card(windowsCard));

        // ---------------------------------------------------------------- footer
        var cancel = Ui.Button("Cancel", "FK.Button.SecondaryLarge", (_, _) => Close());
        cancel.IsCancel = true;
        var saveButton = Ui.Button("Save", "FK.Button.Primary", (_, _) => TrySave());
        saveButton.Margin = new Thickness(12, 0, 0, 0);
        var hint = Ui.Note("Changes apply when you tap Save.");
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(0, 0, 12, 0);
        var footerRow = new DockPanel();
        DockPanel.SetDock(saveButton, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        footerRow.Children.Add(saveButton);
        footerRow.Children.Add(cancel);
        footerRow.Children.Add(hint);
        var footerStack = new StackPanel();
        footerStack.Children.Add(_summary);
        footerStack.Children.Add(footerRow);
        var footer = new Border { Padding = new Thickness(24, 12, 24, 12), BorderThickness = new Thickness(0, 1, 0, 0), Child = footerStack };
        footer.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.Border");
        footer.SetResourceReference(Border.BackgroundProperty, "FK.Brush.Surface");

        var pages = new Grid();
        var pageContents = new[] { gestures, menu, behaviour };
        for (int i = 0; i < 3; i++)
        {
            _pages[i] = new ScrollViewer
            {
                Content = pageContents[i],
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly,
                Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed,
            };
            pages.Children.Add(_pages[i]);
            int tab = i;
            _tabs[i].Checked += (_, _) => ShowTab(tab);
        }
        _tabs[0].IsChecked = true;

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(pages);
        Content = root;

        for (int i = 0; i < Edges.Length; i++)
        {
            var edge = Edges[i];
            _placement[i].Checked += (_, _) => OnPlacementChanged(edge);
        }
        _placement[Array.IndexOf(Edges, dock)].IsChecked = true;
        OnPlacementChanged(dock);
    }

    private static StackPanel Page() => new() { Margin = new Thickness(24, 4, 24, 16) };

    private static TextBlock Lede(string text)
    {
        var t = Ui.Note(text);
        t.Margin = new Thickness(0, 0, 0, 12);
        return t;
    }

    private static bool FromTouch(MouseEventArgs e) =>
        e.StylusDevice != null && e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch;

    private void ShowTab(int tab)
    {
        for (int i = 0; i < _pages.Length; i++)
            _pages[i].Visibility = i == tab ? Visibility.Visible : Visibility.Collapsed;
        if (_tabs[tab].IsChecked != true) _tabs[tab].IsChecked = true;
    }

    // ------------------------------------------------------------------ expandable rows

    /// <summary>Only one row is open at a time: opening one closes the others.</summary>
    private void OnRowOpened(ExpandRow opened)
    {
        foreach (var r in _openable.ToList())
            if (r != opened && r.IsOpen) r.SetOpen(false);
        if (!_openable.Contains(opened)) _openable.Add(opened);
    }

    /// <summary>
    /// A card row (heading, key caps or "Off", a switch or spacer, and a chevron) with an editor under it that the
    /// chevron opens. At least 60 high.
    /// </summary>
    private sealed class ExpandRow
    {
        public readonly StackPanel Root = new();
        public readonly Grid Header = new() { MinHeight = 60, Background = System.Windows.Media.Brushes.Transparent };
        public readonly TextBlock Heading;
        public readonly TextBlock Note;
        public readonly StackPanel Trailing = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly FrameworkElement _body;
        private readonly Button _chevron;
        private readonly Action<ExpandRow> _opened;
        private string _name;
        public readonly int Tab;
        public bool IsOpen { get; private set; }
        public event Action? OpenChanged;

        public ExpandRow(string name, FrameworkElement? glyph, FrameworkElement trailing, FrameworkElement? toggle,
                         FrameworkElement body, int tab, Action<ExpandRow> opened)
        {
            _name = name;
            _opened = opened;
            Tab = tab;
            Header.Margin = new Thickness(16, 0, 8, 0);
            Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // glyph
            Header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // text
            Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // caps
            Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // toggle
            Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // chevron
            if (glyph != null)
            {
                glyph.Margin = new Thickness(0, 0, 12, 0);
                glyph.VerticalAlignment = VerticalAlignment.Center;
                Header.Children.Add(glyph);
            }
            Heading = Ui.Title(name);
            Note = Ui.Note("", "FK.Brush.Ink3");
            Note.Margin = new Thickness(0, -2, 0, 0);
            Note.Visibility = Visibility.Collapsed;
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Heading);
            text.Children.Add(Note);
            Grid.SetColumn(text, 1);
            Header.Children.Add(text);
            Trailing.Margin = new Thickness(12, 0, 0, 0);
            Trailing.Children.Add(trailing);
            Grid.SetColumn(Trailing, 2);
            Header.Children.Add(Trailing);
            if (toggle != null)
            {
                toggle.Margin = new Thickness(12, 0, 0, 0);
                toggle.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(toggle, 3);
                Header.Children.Add(toggle);
            }
            _chevron = Ui.Chevron(name, (_, _) => SetOpen(!IsOpen));
            _chevron.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(_chevron, 4);
            Header.Children.Add(_chevron);

            _body = body;
            body.Margin = new Thickness(16, 4, 16, 16);
            body.Visibility = Visibility.Collapsed;
            Root.Children.Add(Header);
            Root.Children.Add(body);
        }

        public void Rename(string name)
        {
            _name = name;
            Heading.Text = name;
            Ui.SetChevron(_chevron, IsOpen, name);
        }

        public void SetOpen(bool open)
        {
            IsOpen = open;
            _body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Ui.SetChevron(_chevron, open, _name);
            OpenChanged?.Invoke();
            if (open)
            {
                _opened(this);
                _body.Dispatcher.BeginInvoke(new Action(() => Root.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
    }

    // ------------------------------------------------------------------ swipes

    private sealed class SwipeRow
    {
        public readonly SwipeSlot Slot;
        public readonly ExpandRow Row;
        public readonly CheckBox Enabled;
        public readonly ActionEditor Editor = new();
        private readonly System.Windows.Shapes.Path _glyph;
        private readonly StackPanel _caps;
        private readonly TextBlock _off;

        public SwipeRow(SwipeSlot slot, ActionConfig? action, Action<ExpandRow> opened)
        {
            Slot = slot;
            Editor.Load(action);
            var glyph = Ui.Glyph("FK.Icon.ArrowUp", out _glyph);
            _caps = Ui.Keys(action);
            _off = Ui.Note("Off", "FK.Brush.Ink3");
            _off.VerticalAlignment = VerticalAlignment.Center;
            var trailing = new Grid();
            trailing.Children.Add(_caps);
            trailing.Children.Add(_off);
            Enabled = Ui.Toggle("Swipe");
            Enabled.IsChecked = action != null;
            Row = new ExpandRow("Swipe", glyph, trailing, Enabled, Editor, GesturesTab, opened);
            Enabled.Checked += (_, _) => { Refresh(); Row.SetOpen(true); };
            Enabled.Unchecked += (_, _) => Refresh();
            Editor.Changed += Refresh;
            Refresh();
        }

        private void Refresh()
        {
            bool on = Enabled.IsChecked == true;
            Ui.SetKeys(_caps, on ? Editor.Build() : null);
            _caps.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _off.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            Editor.IsEnabled = on;
            _glyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, on ? "FK.Brush.Ink" : "FK.Brush.Ink3");
        }

        /// <summary>Names the row for the swipe it is when the button is on <paramref name="edge"/>.</summary>
        public void Relabel(DockEdge edge)
        {
            var dir = SwipesConfig.DirectionFor(Slot, edge);
            string name = "Swipe " + dir.ToString().ToLowerInvariant();
            Row.Rename(name);
            System.Windows.Automation.AutomationProperties.SetName(Enabled, name);
            _glyph.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "FK.Icon.Arrow" + dir);
            Row.Note.Text = Slot == SwipeSlot.Inward ? "Into the screen" : "";
            Row.Note.Visibility = Slot == SwipeSlot.Inward ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // ------------------------------------------------------------------ placement

    private DockEdge SelectedEdge
    {
        get
        {
            for (int i = 0; i < Edges.Length; i++)
                if (_placement[i].IsChecked == true) return Edges[i];
            return _working.Position?.Dock ?? DockEdge.Right;
        }
    }

    private void OnPlacementChanged(DockEdge edge)
    {
        _bottomNote.Visibility = edge == DockEdge.Bottom ? Visibility.Visible : Visibility.Collapsed;
        _dockedNote.Text = $"The button is docked {edge.ToString().ToLowerInvariant()}.";
        _previewEdges[Array.IndexOf(Edges, edge)].IsChecked = true;
        foreach (var row in _swipeRows) row.Relabel(edge);
    }

    // ------------------------------------------------------------------ window placement

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;

        if (TryFindResource("FK.Theme.IsDark") is true)
        {
            int on = 1;
            try { DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, sizeof(int)); }
            catch (DllNotFoundException) { }
        }

        // Centre on the screen the button is on, sized to fit its work area.
        IntPtr hmon = _anchor != IntPtr.Zero
            ? MonitorFromWindow(_anchor, MONITOR_DEFAULTTONEAREST)
            : MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY);
        var work = GetWorkArea(hmon);
        double scale = GetMonitorScale(hmon);
        int w = (int)Math.Min(Width * scale, work.Width - 32 * scale);
        int h = (int)Math.Min(Height * scale, work.Height - 32 * scale);
        int x = work.Left + (work.Width - w) / 2;
        int y = work.Top + (work.Height - h) / 2;
        SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    // ------------------------------------------------------------------ behaviour steppers

    private void RefreshSteppers()
    {
        _holdValue.Text = $"{_holdDelay} ms";
        _sizeValue.Text = $"{_buttonSize:0} px";
    }

    // ------------------------------------------------------------------ menu buttons

    private sealed class SlotRow
    {
        public required ExpandRow Row;
        public required Border Container;
        public required TextBox Label;
        public required ErrorText LabelError;
        public required ActionEditor Editor;
        public required Button Up, Down;
        public required TextBlock Position;
        public required FrameworkElement Tools, Caps;
        public SlotConfig? Original;
    }

    private void AddSlot()
    {
        if (_rows.Count >= AppConfig.MaxSlots) return;
        var row = AddRow(new SlotConfig { Label = "Button " + (_rows.Count + 1), Action = new ActionConfig { Type = "keys", Keys = "" } });
        RefreshSlots();
        row.Row.SetOpen(true);
    }

    private SlotRow AddRow(SlotConfig slot)
    {
        SlotRow? row = null;

        // Drag handle (32 x 44): reorders by dragging; Move up and Move down do the same from the open row.
        var gripIcon = Theme.Icon("FK.Icon.Grip", "FK.Brush.Ink3", 24, 2.5);
        gripIcon.HorizontalAlignment = HorizontalAlignment.Center;
        gripIcon.VerticalAlignment = VerticalAlignment.Center;
        var grip = new Border { Width = 32, Height = 44, Background = System.Windows.Media.Brushes.Transparent, Child = gripIcon, Cursor = Cursors.SizeNS };
        grip.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Xs");
        grip.PreviewTouchDown += (_, e) =>
        {
            // Before the list's touch panning starts, so the finger drags the row rather than scrolling.
            if (_dragRow != null || !_slotPanel.CaptureTouch(e.TouchDevice)) return;
            _pages[MenuTab].PanningMode = PanningMode.None;
            _dragTouch = e.TouchDevice.Id;
            BeginDrag(row!);
            e.Handled = true;
        };
        grip.MouseLeftButtonDown += (_, e) =>
        {
            if (FromTouch(e) || _dragRow != null || !_slotPanel.CaptureMouse()) return;
            BeginDrag(row!);
            e.Handled = true;
        };

        var position = Ui.Text("", "FK.Font.LabelSize", weight: FontWeights.SemiBold);
        position.HorizontalAlignment = HorizontalAlignment.Center;
        position.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Documents.Typography.SetNumeralAlignment(position, FontNumeralAlignment.Tabular);
        var circle = new Border { Width = 28, Height = 28, BorderThickness = new Thickness(1), Child = position, Margin = new Thickness(8, 0, 0, 0) };
        Pill.SetIsPill(circle, true);
        circle.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceAlt");
        circle.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.BorderInput");
        var lead = new StackPanel { Orientation = Orientation.Horizontal };
        lead.Children.Add(grip);
        lead.Children.Add(circle);

        var up = Ui.IconButton("FK.Icon.ArrowUp", "Move up", (_, _) => Move(row!, -1));
        var down = Ui.IconButton("FK.Icon.ArrowDown", "Move down", (_, _) => Move(row!, +1));
        var remove = Ui.IconButton("FK.Icon.Trash", "Remove", (_, _) => Remove(row!));
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(up);
        tools.Children.Add(down);
        tools.Children.Add(remove);
        var caps = Ui.Keys(slot.Action);
        var trailing = new Grid();
        trailing.Children.Add(caps);
        trailing.Children.Add(tools);

        var label = Ui.TextBox(slot.Label);
        label.MaxLength = 24;
        var labelError = new ErrorText();
        var editor = new ActionEditor();
        editor.Load(slot.Action);
        var body = new StackPanel();
        body.Children.Add(Ui.Label("Label", top: 0));
        body.Children.Add(label);
        body.Children.Add(labelError);
        editor.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(editor);

        var expand = new ExpandRow(slot.Label ?? "", lead, trailing, null, body, MenuTab, OnRowOpened);
        expand.Header.Margin = new Thickness(4, 0, 8, 0);
        expand.Header.MinHeight = 56;
        expand.Heading.Margin = new Thickness(4, 0, 0, 0);
        // Caps when closed; Move up, Move down and Remove when open.
        var container = new Border { Child = expand.Root };
        container.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Md");

        row = new SlotRow
        {
            Row = expand, Container = container, Label = label, LabelError = labelError, Editor = editor,
            Up = up, Down = down, Position = position, Tools = tools, Caps = caps, Original = slot,
        };
        label.TextChanged += (_, _) => expand.Rename(label.Text.Trim());
        editor.Changed += () => Ui.SetKeys(caps, editor.Build());
        expand.OpenChanged += () => UpdateTrailing(row);
        _rows.Add(row);
        UpdateTrailing(row);
        return row;
    }

    private static void UpdateTrailing(SlotRow r)
    {
        r.Caps.Visibility = r.Row.IsOpen ? Visibility.Collapsed : Visibility.Visible;
        r.Tools.Visibility = r.Row.IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Move(SlotRow row, int delta)
    {
        int i = _rows.IndexOf(row), j = i + delta;
        if (i < 0 || j < 0 || j >= _rows.Count) return;
        (_rows[i], _rows[j]) = (_rows[j], _rows[i]);
        RefreshSlots();
    }

    private void Remove(SlotRow row)
    {
        _rows.Remove(row);
        _openable.Remove(row.Row);
        RefreshSlots();
    }

    private void RefreshSlots()
    {
        _slotPanel.Children.Clear();
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            if (i > 0) _slotPanel.Children.Add(Ui.Divider());
            r.Position.Text = (i + 1).ToString();
            r.Up.IsEnabled = i > 0;
            r.Down.IsEnabled = i < _rows.Count - 1;
            System.Windows.Automation.AutomationProperties.SetName(r.Container, $"Menu button {i + 1}");
            _slotPanel.Children.Add(r.Container);
            UpdateTrailing(r);
        }
        _slotCard.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        bool full = _rows.Count >= AppConfig.MaxSlots;
        _addButton.IsEnabled = !full;
        _slotCount.Text = _rows.Count == 0
            ? $"No menu buttons yet. You can add up to {AppConfig.MaxSlots}."
            : full
                ? $"{_rows.Count} of {AppConfig.MaxSlots} menu buttons. The menu is full; remove one to add another."
                : $"{_rows.Count} of {AppConfig.MaxSlots} menu buttons";
    }

    // Drag to reorder: the list captures the pointer, so rows can be re-ordered under it.

    private void BeginDrag(SlotRow row)
    {
        _dragRow = row;
        row.Container.SetResourceReference(Border.BackgroundProperty, "FK.Brush.HoverTint");
    }

    private void DragTo(double y)
    {
        if (_dragRow == null) return;
        int from = _rows.IndexOf(_dragRow);
        int to = 0;
        foreach (var r in _rows)
        {
            if (r == _dragRow) continue;
            var top = r.Container.TranslatePoint(new Point(0, 0), _slotPanel).Y;
            if (y > top + r.Container.ActualHeight / 2) to++;
        }
        if (from < 0 || to == from) return;
        _rows.RemoveAt(from);
        _rows.Insert(to, _dragRow);
        RefreshSlots();
    }

    private void EndDrag()
    {
        var row = _dragRow;
        _dragRow = null;
        _dragTouch = null;
        row?.Container.ClearValue(Border.BackgroundProperty);
        if (_slotPanel.IsMouseCaptured) _slotPanel.ReleaseMouseCapture();
        _slotPanel.ReleaseAllTouchCaptures();
        _pages[MenuTab].PanningMode = PanningMode.VerticalOnly;
    }

    // ------------------------------------------------------------------ save

    private void TrySave()
    {
        int problems = 0;
        (int tab, ExpandRow row)? first = null;
        void Fail(int tab, ExpandRow row)
        {
            problems++;
            first ??= (tab, row);
        }

        if (!_tapEditor.Validate()) Fail(GesturesTab, _tapRow);
        foreach (var s in _swipeRows)
            if (s.Enabled.IsChecked == true && !s.Editor.Validate()) Fail(GesturesTab, s.Row);
        foreach (var r in _rows)
        {
            bool labelOk = r.Label.Text.Trim().Length > 0;
            r.Label.Tag = labelOk ? null : "error";
            r.LabelError.Show(labelOk ? null : "Enter a label, like Copy.");
            if (!labelOk) Fail(MenuTab, r.Row);
            if (!r.Editor.Validate()) Fail(MenuTab, r.Row);
        }
        if (first is { } f)
        {
            // Take the person to the first field that needs fixing.
            ShowTab(f.tab);
            f.row.SetOpen(true);
            foreach (var r in _rows) UpdateTrailing(r);
            _summary.Show(problems == 1 ? "Fix the field marked above, then tap Save." : $"Fix the {problems} fields marked above, then tap Save.");
            return;
        }

        var cfg = ConfigStore.Clone(_working);
        cfg.Tap = _tapEditor.Build();
        cfg.Slots = _rows.Select(r => (SlotConfig?)new SlotConfig
        {
            Label = r.Label.Text.Trim(),
            Action = r.Editor.Build(),
            Extra = r.Original?.Extra,
        }).ToList();
        cfg.Swipes ??= new SwipesConfig();
        foreach (var s in _swipeRows)
            cfg.Swipes.Set(s.Slot, s.Enabled.IsChecked == true ? s.Editor.Build() : null);

        var edge = SelectedEdge;
        cfg.Position ??= new PositionConfig();
        var oldEdge = cfg.Position.Dock;
        cfg.Position.Edge = PositionConfig.EdgeName(edge);
        // Switching between a side and the top/bottom changes what the percent measures; start centred.
        bool oldVertical = oldEdge is DockEdge.Left or DockEdge.Right, newVertical = edge is DockEdge.Left or DockEdge.Right;
        if (oldVertical != newVertical) cfg.Position.Percent = 50;

        cfg.HoldDelayMs = _holdDelay;
        cfg.ButtonSize = _buttonSize;
        cfg.ShowSettingsInMenu = _showGear.IsChecked == true;
        cfg.SwipeRepeat = _swipeRepeat.IsChecked == true;

        // Touch keyboard. Hiding: remember what's there first, save, then write Never, so the previous value is
        // never lost. Showing: put the previous value back first, then save without the record.
        bool wantHidden = _hideKeyboard.IsChecked == true;
        bool hideKeyboard = wantHidden && !TouchKeyboard.IsHidden();
        string? error = null;
        if (hideKeyboard)
        {
            cfg.TouchKeyboardRestore = new TouchKeyboardRestore { Previous = TouchKeyboard.ReadTapInvoke() };
        }
        else if (!wantHidden && _keyboardHidden)
        {
            // No record means FloatKey didn't set it; deleting the value returns to Windows' default.
            error = TouchKeyboard.Restore(cfg.TouchKeyboardRestore?.Previous);
            if (error == null) cfg.TouchKeyboardRestore = null;
        }

        if (error == null) error = _save(cfg);
        if (error == null && hideKeyboard) error = TouchKeyboard.Hide();
        if (error == null)
        {
            bool wantStartup = _startup.IsChecked == true;
            if (wantStartup && _startupState != StartupRegistration.State.OnThisExe)
                error = StartupRegistration.Apply(true);
            else if (!wantStartup && _startupState != StartupRegistration.State.Off)
                error = StartupRegistration.Apply(false);
        }

        if (error != null)
        {
            _summary.Show(error);
            return;
        }
        Close();
    }
}
