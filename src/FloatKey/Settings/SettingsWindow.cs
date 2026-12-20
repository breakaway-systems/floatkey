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
/// Touch-first settings: the tap action, the menu buttons, and behaviour. A normal, activating
/// window (text fields need focus and the touch keyboard). Save writes config.json and applies live.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private const int HoldMin = 150, HoldMax = 1500, HoldStep = 50;
    private const int SizeMin = 56, SizeMax = 160, SizeStep = 4;

    private readonly AppConfig _working;
    private readonly Func<AppConfig, string?> _save;
    private readonly IntPtr _anchor;

    private readonly ActionEditor _tapEditor = new();
    private readonly List<SlotRow> _rows = new();
    private readonly StackPanel _slotPanel = new();
    private readonly Button _addButton;
    private readonly TextBlock _slotCount;
    private readonly TextBlock _holdValue, _sizeValue;
    private readonly CheckBox _showGear, _startup, _swipeRepeat, _hideKeyboard;
    private readonly TextBlock _startupNote;
    private readonly ErrorText _summary = new();
    private readonly Dictionary<DockEdge, RadioButton> _placement = new();
    private readonly TextBlock _bottomNote;
    private readonly List<SwipeRow> _swipeRows = new();
    private int _holdDelay;
    private double _buttonSize;
    private readonly StartupRegistration.State _startupState;
    private readonly bool _keyboardHidden;

    public SettingsWindow(AppConfig working, string? loadError, IntPtr anchor, Func<AppConfig, string?> save)
    {
        _working = working;
        _save = save;
        _anchor = anchor;

        Title = "FloatKey settings";
        Width = 600;
        Height = 820;
        MinWidth = 420;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = true;
        SetResourceReference(BackgroundProperty, "FK.Brush.Surface");
        SetResourceReference(ForegroundProperty, "FK.Brush.Ink");
        SetResourceReference(FontFamilyProperty, "FK.Font.Family");
        SetResourceReference(FontSizeProperty, "FK.Font.BodySize");
        // Stop the whole window from bouncing when a touch pan hits the end of a list.
        ManipulationBoundaryFeedback += (_, e) => e.Handled = true;

        var content = new StackPanel { Margin = new Thickness(24, 24, 24, 32), MaxWidth = 640 };
        content.Children.Add(Ui.H2("Settings"));
        var intro = Ui.Lede("Changes apply when you tap Save.");
        intro.Margin = new Thickness(0, 4, 0, 0);
        content.Children.Add(intro);

        if (loadError != null)
        {
            var banner = new ErrorText();
            banner.Show(loadError + " Saving here replaces the file with these settings.");
            content.Children.Add(banner);
        }

        // Tap action
        content.Children.Add(Ui.H3("Tap action"));
        content.Children.Add(Ui.Lede("One tap on the button sends this."));
        _tapEditor.Load(working.Tap);
        content.Children.Add(Ui.Card(_tapEditor));

        // Swipe actions
        content.Children.Add(Ui.H3("Swipe actions"));
        content.Children.Add(Ui.Lede("A short, quick swipe on the button sends these. The direction that points off the screen can't be used where the button is docked; its setting is kept for other placements."));
        var swipes = working.Swipes ?? new SwipesConfig();
        foreach (var dir in new[] { SwipeDir.Up, SwipeDir.Down, SwipeDir.Left, SwipeDir.Right })
            content.Children.Add(AddSwipeRow(dir, swipes.Get(dir)).Card);
        var repeat = new StackPanel();
        _swipeRepeat = Ui.Switch("Hold a swipe to repeat it");
        _swipeRepeat.IsChecked = working.SwipeRepeat;
        repeat.Children.Add(_swipeRepeat);
        var repeatNote = Ui.Text("Swipe and keep your finger there: a Keys action repeats like a held key, at your keyboard's repeat delay and rate, until you let go. Text and Launch app fire once.",
                                 "FK.Font.SmallSize", "FK.Brush.Ink2");
        repeatNote.Margin = new Thickness(0, 4, 0, 0);
        repeat.Children.Add(repeatNote);
        content.Children.Add(Ui.Card(repeat));

        // Menu buttons
        content.Children.Add(Ui.H3("Menu buttons"));
        content.Children.Add(Ui.Lede("Hold the button to open the menu, then tap one of these. They appear top to bottom in this order, after the Arrows button."));
        content.Children.Add(_slotPanel);
        _slotCount = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Ink2");
        _slotCount.Margin = new Thickness(0, 4, 0, 8);
        content.Children.Add(_slotCount);
        _addButton = Ui.Button("Add menu button", "FK.Button.Secondary", (_, _) => AddSlot());
        _addButton.HorizontalAlignment = HorizontalAlignment.Left;
        content.Children.Add(_addButton);
        foreach (var slot in working.Slots ?? new List<SlotConfig?>())
            if (slot != null) AddRow(slot);
        RefreshSlots();

        // Behaviour
        content.Children.Add(Ui.H3("Behaviour"));
        var behaviour = new StackPanel();

        behaviour.Children.Add(Ui.Label("Placement"));
        var placementRow = new WrapPanel();
        foreach (var edge in new[] { DockEdge.Left, DockEdge.Top, DockEdge.Right, DockEdge.Bottom })
        {
            var r = Ui.Segment(edge.ToString(), "fk-placement");
            r.IsChecked = working.Position?.Dock == edge;
            r.Checked += (_, _) => OnPlacementChanged();
            _placement[edge] = r;
            placementRow.Children.Add(r);
        }
        behaviour.Children.Add(placementRow);
        _bottomNote = Ui.Text("Bottom sits just above the taskbar, where it is easy to hit by accident. Not recommended.",
                              "FK.Font.SmallSize", "FK.Brush.Ink2");
        behaviour.Children.Add(_bottomNote);
        behaviour.Children.Add(Ui.Lede("To move the button, hold it until the menu appears, then drag. It snaps to the left, top or right edge."));

        _holdDelay = working.HoldDelayMs;
        _buttonSize = working.ButtonSize;
        behaviour.Children.Add(Stepper("Hold to open the menu", out _holdValue,
            () => { _holdDelay = Math.Max(HoldMin, _holdDelay - HoldStep); RefreshSteppers(); },
            () => { _holdDelay = Math.Min(HoldMax, _holdDelay + HoldStep); RefreshSteppers(); }));
        behaviour.Children.Add(Stepper("Button size", out _sizeValue,
            () => { _buttonSize = Math.Max(SizeMin, _buttonSize - SizeStep); RefreshSteppers(); },
            () => { _buttonSize = Math.Min(SizeMax, _buttonSize + SizeStep); RefreshSteppers(); }));
        RefreshSteppers();

        _showGear = Ui.Switch("Show Settings in the menu");
        _showGear.IsChecked = working.ShowSettingsInMenu;
        _showGear.Margin = new Thickness(0, 12, 0, 0);
        behaviour.Children.Add(_showGear);
        behaviour.Children.Add(Ui.Lede("Adds a Settings target at the lower end of the half circle. The tray menu always has Settings."));

        _startup = Ui.Switch("Start FloatKey when you sign in");
        _startupState = StartupRegistration.Read(out string? registeredPath);
        _startup.IsChecked = _startupState != StartupRegistration.State.Off;
        behaviour.Children.Add(_startup);
        _startupNote = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Ink2");
        if (_startupState == StartupRegistration.State.OnOtherExe)
        {
            _startupNote.Text = $"Windows starts a different copy at sign-in: {registeredPath}. Save with this on to start this copy instead.";
        }
        else
        {
            _startupNote.Visibility = Visibility.Collapsed;
        }
        behaviour.Children.Add(_startupNote);

        // The registry is the source of truth; config.json only remembers what to put back.
        _hideKeyboard = Ui.Switch("Keep the touch keyboard hidden");
        _keyboardHidden = TouchKeyboard.IsHidden();
        _hideKeyboard.IsChecked = _keyboardHidden;
        _hideKeyboard.Margin = new Thickness(0, 12, 0, 0);
        behaviour.Children.Add(_hideKeyboard);
        behaviour.Children.Add(Ui.Lede("Show keyboard actions still open it. If it keeps appearing, sign out and back in."));
        content.Children.Add(Ui.Card(behaviour));

        var scroller = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly,
        };

        // Footer: error summary, Cancel, Save
        var cancel = Ui.Button("Cancel", "FK.Button.Secondary", (_, _) => Close());
        cancel.MinHeight = 56;
        cancel.IsCancel = true;
        var saveButton = Ui.Button("Save", "FK.Button.Primary", (_, _) => TrySave());
        saveButton.Margin = new Thickness(12, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(saveButton);
        var footerStack = new StackPanel();
        _summary.Margin = new Thickness(0, 0, 0, 12);
        footerStack.Children.Add(_summary);
        footerStack.Children.Add(buttons);
        var footer = new Border { Padding = new Thickness(24, 16, 24, 16), BorderThickness = new Thickness(0, 1, 0, 0), Child = footerStack };
        footer.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.Border");
        footer.SetResourceReference(Border.BackgroundProperty, "FK.Brush.Surface");

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(scroller);
        Content = root;

        OnPlacementChanged();
    }

    // ------------------------------------------------------------------ placement and swipes

    private DockEdge SelectedEdge
    {
        get
        {
            foreach (var p in _placement)
                if (p.Value.IsChecked == true) return p.Key;
            return _working.Position?.Dock ?? DockEdge.Right;
        }
    }

    private void OnPlacementChanged()
    {
        // Constructor order: the placement chips exist before the bottom note and swipe rows are wired up.
        if (_bottomNote == null) return;
        var edge = SelectedEdge;
        _bottomNote.Visibility = edge == DockEdge.Bottom ? Visibility.Visible : Visibility.Collapsed;
        var inactive = SwipesConfig.InactiveFor(edge);
        foreach (var row in _swipeRows) row.SetAvailable(row.Direction != inactive, edge);
    }

    private sealed class SwipeRow
    {
        public required SwipeDir Direction;
        public required Border Card;
        public required CheckBox Enabled;
        public required TextBlock Title;
        public required ActionEditor Editor;

        public void SetAvailable(bool available, DockEdge edge)
        {
            string name = "Swipe " + Direction.ToString().ToLowerInvariant();
            Title.Text = available ? name : $"{name} · unavailable while docked {edge.ToString().ToLowerInvariant()}";
            Title.SetResourceReference(TextBlock.ForegroundProperty, available ? "FK.Brush.Ink" : "FK.Brush.Ink3");
            Card.IsEnabled = available;
        }
    }

    private SwipeRow AddSwipeRow(SwipeDir dir, ActionConfig? action)
    {
        var title = Ui.Text("Swipe " + dir.ToString().ToLowerInvariant(), weight: FontWeights.SemiBold);
        var enabled = new CheckBox { Content = title, IsChecked = action != null };
        enabled.SetResourceReference(StyleProperty, "FK.Switch");
        var editor = new ActionEditor();
        editor.Load(action);
        editor.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
        enabled.Checked += (_, _) => editor.Visibility = Visibility.Visible;
        enabled.Unchecked += (_, _) => editor.Visibility = Visibility.Collapsed;

        var body = new StackPanel();
        body.Children.Add(enabled);
        body.Children.Add(editor);
        var row = new SwipeRow { Direction = dir, Card = Ui.Card(body), Enabled = enabled, Title = title, Editor = editor };
        _swipeRows.Add(row);
        return row;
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

    private FrameworkElement Stepper(string label, out TextBlock value, Action minus, Action plus)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = Ui.Text(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        var down = Ui.Button("−", "FK.Button.Secondary", (_, _) => minus());
        down.Padding = new Thickness(0);
        down.Width = 56;
        down.MinHeight = 56;
        System.Windows.Automation.AutomationProperties.SetName(down, "Decrease " + label);
        value = Ui.Text("", weight: FontWeights.SemiBold);
        value.TextAlignment = TextAlignment.Center;
        value.VerticalAlignment = VerticalAlignment.Center;
        var up = Ui.Button("+", "FK.Button.Secondary", (_, _) => plus());
        up.Padding = new Thickness(0);
        up.Width = 56;
        up.MinHeight = 56;
        System.Windows.Automation.AutomationProperties.SetName(up, "Increase " + label);

        Grid.SetColumn(down, 1);
        Grid.SetColumn(value, 2);
        Grid.SetColumn(up, 3);
        grid.Children.Add(text);
        grid.Children.Add(down);
        grid.Children.Add(value);
        grid.Children.Add(up);
        return grid;
    }

    private void RefreshSteppers()
    {
        _holdValue.Text = $"{_holdDelay} ms";
        _sizeValue.Text = $"{_buttonSize:0} px";
    }

    // ------------------------------------------------------------------ menu buttons

    private sealed class SlotRow
    {
        public required Border Card;
        public required TextBox Label;
        public required ErrorText LabelError;
        public required ActionEditor Editor;
        public required Button Up, Down;
        public required TextBlock Title;
        public SlotConfig? Original;
    }

    private void AddSlot()
    {
        if (_rows.Count >= AppConfig.MaxSlots) return;
        var row = AddRow(new SlotConfig { Label = "Button " + (_rows.Count + 1), Action = new ActionConfig { Type = "keys", Keys = "" } });
        RefreshSlots();
        row.Card.BringIntoView();
    }

    private SlotRow AddRow(SlotConfig slot)
    {
        var title = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Ink2", FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        SlotRow? row = null;
        var up = Ui.IconButton("FK.Icon.ChevronUp", "Move up", (_, _) => Move(row!, -1));
        var down = Ui.IconButton("FK.Icon.ChevronDown", "Move down", (_, _) => Move(row!, +1));
        var remove = Ui.IconButton("FK.Icon.Close", "Remove", (_, _) => Remove(row!));

        var header = new DockPanel();
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(up);
        tools.Children.Add(down);
        tools.Children.Add(remove);
        DockPanel.SetDock(tools, Dock.Right);
        header.Children.Add(tools);
        header.Children.Add(title);

        var label = Ui.TextBox(slot.Label);
        label.MaxLength = 24;
        var labelError = new ErrorText();
        var editor = new ActionEditor();
        editor.Load(slot.Action);

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(Ui.Label("Label"));
        body.Children.Add(label);
        body.Children.Add(labelError);
        body.Children.Add(editor);

        row = new SlotRow
        {
            Card = Ui.Card(body), Label = label, LabelError = labelError, Editor = editor,
            Up = up, Down = down, Title = title, Original = slot,
        };
        _rows.Add(row);
        return row;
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
        RefreshSlots();
    }

    private void RefreshSlots()
    {
        _slotPanel.Children.Clear();
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            r.Title.Text = i == 0 ? "1 · top" : i == _rows.Count - 1 ? $"{i + 1} · bottom" : (i + 1).ToString();
            r.Up.IsEnabled = i > 0;
            r.Down.IsEnabled = i < _rows.Count - 1;
            _slotPanel.Children.Add(r.Card);
        }

        bool full = _rows.Count >= AppConfig.MaxSlots;
        _addButton.IsEnabled = !full;
        _slotCount.Text = full
            ? $"{_rows.Count} of {AppConfig.MaxSlots} menu buttons. The half circle is full; remove one to add another."
            : $"{_rows.Count} of {AppConfig.MaxSlots} menu buttons.";
    }

    // ------------------------------------------------------------------ save

    private void TrySave()
    {
        int problems = 0;
        if (!_tapEditor.Validate()) problems++;
        foreach (var s in _swipeRows)
            if (s.Enabled.IsChecked == true && !s.Editor.Validate()) problems++;
        foreach (var r in _rows)
        {
            bool labelOk = r.Label.Text.Trim().Length > 0;
            r.Label.Tag = labelOk ? null : "error";
            r.LabelError.Show(labelOk ? null : "Enter a label, like Copy.");
            if (!labelOk) problems++;
            if (!r.Editor.Validate()) problems++;
        }
        if (problems > 0)
        {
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
            cfg.Swipes.Set(s.Direction, s.Enabled.IsChecked == true ? s.Editor.Build() : null);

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
