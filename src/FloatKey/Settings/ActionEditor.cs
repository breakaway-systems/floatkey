using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FloatKey.Settings;

/// <summary>
/// Edits one action entirely by touch: a Keys / Text / Launch app / Show keyboard segmented control, and for keys
/// a combo builder made of Ctrl / Shift / Alt / Win chips beside a key picker (no "press the shortcut" recorder,
/// since the tablet has no keyboard attached).
/// </summary>
internal sealed class ActionEditor : StackPanel
{
    private readonly RadioButton _typeKeys, _typeText, _typeLaunch, _typeKeyboard;
    private readonly FrameworkElement _keysPanel, _textPanel, _launchPanel, _keyboardPanel;
    private readonly ToggleButton _ctrl, _shift, _alt, _win;
    private readonly ComboBox _key;
    private readonly TextBlock _preview, _customNote;
    private readonly TextBox _text, _path, _args;
    private readonly ErrorText _error = new();

    /// <summary>A hand-edited combo the builder can't show; kept as-is until the chips or key change.</summary>
    private string? _customCombo;
    private bool _loading;
    private ActionConfig? _original;

    /// <summary>Anything in the editor changed (to refresh key caps elsewhere).</summary>
    public event Action? Changed;

    public ActionEditor()
    {
        var (types, segs) = Ui.Segmented("Action type", true, "Keys", "Text", "Launch app", "Show keyboard");
        (_typeKeys, _typeText, _typeLaunch, _typeKeyboard) = (segs[0], segs[1], segs[2], segs[3]);
        foreach (var r in segs) r.Checked += (_, _) => { UpdateVisibility(); RaiseChanged(); };
        Children.Add(types);

        // Keys: modifier chips beside the key picker, bottoms aligned.
        _ctrl = Ui.Chip("Ctrl");
        _shift = Ui.Chip("Shift");
        _alt = Ui.Chip("Alt");
        _win = Ui.Chip("Win");
        var chips = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in new[] { _ctrl, _shift, _alt, _win })
        {
            chips.Children.Add(c);
            c.Checked += (_, _) => OnComboEdited();
            c.Unchecked += (_, _) => OnComboEdited();
        }
        _win.Margin = new Thickness(0);
        var modifiers = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 16, 0) };
        modifiers.Children.Add(Ui.Label("Modifiers", top: 0));
        modifiers.Children.Add(chips);

        _key = new ComboBox { ItemsSource = KeyCatalog.All, SelectedItem = KeyCatalog.None, MinWidth = 120 };
        _key.SetResourceReference(StyleProperty, "FK.ComboBox");
        System.Windows.Automation.AutomationProperties.SetName(_key, "Key");
        _key.SelectionChanged += (_, _) => OnComboEdited();
        var keyField = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        keyField.Children.Add(Ui.Label("Key", top: 0));
        keyField.Children.Add(_key);

        var keysRow = new Grid();
        keysRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        keysRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        keysRow.Children.Add(modifiers);
        Grid.SetColumn(keyField, 1);
        keysRow.Children.Add(keyField);

        _preview = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Ink2");
        _preview.Margin = new Thickness(0, 8, 0, 0);
        _customNote = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Ink2");
        _customNote.Margin = new Thickness(0, 4, 0, 0);
        _customNote.Visibility = Visibility.Collapsed;
        var keysPanel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        keysPanel.Children.Add(keysRow);
        keysPanel.Children.Add(_preview);
        keysPanel.Children.Add(_customNote);
        _keysPanel = keysPanel;
        Children.Add(_keysPanel);

        // Text
        _text = Ui.TextBox();
        _text.AcceptsReturn = true;
        _text.TextWrapping = TextWrapping.Wrap;
        _text.MinHeight = 112;
        _text.VerticalContentAlignment = VerticalAlignment.Top;
        _text.TextChanged += (_, _) => RaiseChanged();
        var textPanel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        textPanel.Children.Add(Ui.Label("Text to type", top: 0));
        textPanel.Children.Add(_text);
        _textPanel = textPanel;
        Children.Add(_textPanel);

        // Launch
        _path = Ui.TextBox();
        _path.TextChanged += (_, _) => RaiseChanged();
        var browse = Ui.Button("Browse", "FK.Button.Secondary", (_, _) => Browse());
        browse.Margin = new Thickness(8, 0, 0, 0);
        browse.VerticalAlignment = VerticalAlignment.Bottom;
        var pathRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        pathRow.Children.Add(browse);
        pathRow.Children.Add(_path);
        _args = Ui.TextBox();
        var launchPanel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        launchPanel.Children.Add(Ui.Label("Program, file or web address", top: 0));
        launchPanel.Children.Add(pathRow);
        launchPanel.Children.Add(Ui.Label("Arguments", optional: true));
        launchPanel.Children.Add(_args);
        _launchPanel = launchPanel;
        Children.Add(_launchPanel);

        // Show keyboard: nothing to set
        var keyboardNote = Ui.Text("Shows the Windows touch keyboard, or hides it if it is showing. Works even when the touch keyboard is kept hidden.",
                                   "FK.Font.SmallSize", "FK.Brush.Ink2");
        keyboardNote.Margin = new Thickness(0, 12, 0, 0);
        _keyboardPanel = keyboardNote;
        Children.Add(_keyboardPanel);

        Children.Add(_error);
        Load(null);
    }

    private void RaiseChanged()
    {
        if (!_loading) Changed?.Invoke();
    }

    public void Load(ActionConfig? action)
    {
        _loading = true;
        _original = action;
        string type = (action?.Type ?? "keys").Trim().ToLowerInvariant();
        (type switch { "text" => _typeText, "launch" => _typeLaunch, "keyboard" => _typeKeyboard, _ => _typeKeys }).IsChecked = true;

        _customCombo = null;
        string? combo = type == "keys" ? action?.Keys : null;
        if (KeyCatalog.TryDecompose(combo, out bool ctrl, out bool shift, out bool alt, out bool win, out var key))
        {
            _ctrl.IsChecked = ctrl; _shift.IsChecked = shift; _alt.IsChecked = alt; _win.IsChecked = win;
            _key.SelectedItem = key;
        }
        else
        {
            _ctrl.IsChecked = _shift.IsChecked = _alt.IsChecked = _win.IsChecked = false;
            _key.SelectedItem = KeyCatalog.None;
            _customCombo = combo;
        }
        _text.Text = type == "text" ? action?.Text ?? "" : "";
        _path.Text = type == "launch" ? action?.Path ?? "" : "";
        _args.Text = type == "launch" ? action?.Args ?? "" : "";
        _loading = false;
        UpdatePreview();
        UpdateVisibility();
        _error.Show(null);
    }

    private void OnComboEdited()
    {
        if (_loading) return;
        _customCombo = null; // any edit in the builder replaces a hand-edited combo
        UpdatePreview();
        RaiseChanged();
    }

    private string CurrentCombo() => _customCombo ?? KeyCatalog.Compose(
        _ctrl.IsChecked == true, _shift.IsChecked == true, _alt.IsChecked == true, _win.IsChecked == true,
        (_key.SelectedItem as KeyChoice)?.Token);

    private void UpdatePreview()
    {
        string combo = CurrentCombo();
        _preview.Text = combo.Length == 0 ? "Sends nothing yet. Pick a key, a modifier, or both." : "Sends " + combo;
        if (_customCombo != null)
        {
            _customNote.Text = "This combo was set in config.json and is kept as written. Changing the chips or key above replaces it.";
            _customNote.Visibility = Visibility.Visible;
        }
        else
        {
            _customNote.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateVisibility()
    {
        _keysPanel.Visibility = _typeKeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _textPanel.Visibility = _typeText.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _launchPanel.Visibility = _typeLaunch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _keyboardPanel.Visibility = _typeKeyboard.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Browse()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a program or file",
            Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*",
            CheckFileExists = true,
        };
        try
        {
            string current = Environment.ExpandEnvironmentVariables(_path.Text.Trim());
            string? dir = Path.GetDirectoryName(current);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        }
        catch (ArgumentException) { }
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) _path.Text = dlg.FileName;
    }

    /// <summary>Checks the current values and shows an inline error naming the fix. Returns true when valid.</summary>
    public bool Validate()
    {
        string? error = null;
        _path.Tag = null;
        _text.Tag = null;
        if (_typeKeys.IsChecked == true)
        {
            string combo = CurrentCombo();
            if (combo.Length == 0) error = "Pick a key or turn on at least one modifier.";
            else
            {
                try { InputSender.Parse(combo); }
                catch (FormatException ex) { error = ex.Message + " Pick the keys again with the chips and key list."; }
            }
        }
        else if (_typeText.IsChecked == true)
        {
            if (_text.Text.Length == 0) { error = "Enter the text to type."; _text.Tag = "error"; }
        }
        else if (_typeLaunch.IsChecked == true)
        {
            string p = _path.Text.Trim();
            if (p.Length == 0) { error = "Enter a program, file or web address, or tap Browse."; _path.Tag = "error"; }
            else if (!p.Contains('%') && !p.Contains("://") && Path.IsPathRooted(p) && !File.Exists(p) && !Directory.Exists(p))
            {
                error = "Nothing exists at that path. Check it or tap Browse.";
                _path.Tag = "error";
            }
        }
        _error.Show(error);
        return error == null;
    }

    public ActionConfig Build()
    {
        // Keep unknown hand-edited properties when the type is unchanged.
        var extra = _original?.Extra;
        if (_typeText.IsChecked == true) return new ActionConfig { Type = "text", Text = _text.Text, Extra = extra };
        if (_typeKeyboard.IsChecked == true) return new ActionConfig { Type = "keyboard", Extra = extra };
        if (_typeLaunch.IsChecked == true)
            return new ActionConfig
            {
                Type = "launch",
                Path = _path.Text.Trim(),
                Args = string.IsNullOrWhiteSpace(_args.Text) ? null : _args.Text.Trim(),
                Extra = extra,
            };
        return new ActionConfig { Type = "keys", Keys = CurrentCombo(), Extra = extra };
    }

    /// <summary>A short default label for a new slot, from the action.</summary>
    public string Describe() => Build().Describe();
}
