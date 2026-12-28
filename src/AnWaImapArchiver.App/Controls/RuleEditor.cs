using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Windows;

using MaterialDesignThemes.Wpf;

namespace AnWaImapArchiver.Controls;

/// <summary>An entry of a selection; screen readers read the text.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// Builds the fields for the parts of a rule, for the form and for the selected block of the graph. A field changes the
/// rule at once and calls <paramref name="changed"/>, with true when other fields have to appear or disappear.
/// </summary>
public sealed class RuleEditor(IReadOnlyList<string> folders, IReadOnlyList<MoveAccount> accounts, Action<bool> changed)
{
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");
    private static readonly Thickness s_gap = new(0, 0, 8, 6);
    private readonly HashSet<RuleCondition> _shown = [];
    private readonly List<(TextBlock Text, RuleCondition Condition)> _repeats = [];
    private Rule? _rule;

    /// <summary>The name of the account for its identity.</summary>
    public string AccountName(string identity) => accounts.FirstOrDefault(a => a.Identity.Equals(identity, StringComparison.OrdinalIgnoreCase))?.Name ?? "unbekanntes Konto";

    #region Scope

    public FrameworkElement ForScope(RuleScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.Place == RulePlace.View)
        {
            var text = new TextBlock { Text = "Die Mails, die in der Liste stehen: aus dem gewählten Konto und Ordner, begrenzt durch das Suchfeld.", TextWrapping = TextWrapping.Wrap, Margin = s_gap };
            text.SetResourceReference(FrameworkElement.StyleProperty, "AnWaSoft.Text.Muted");
            return text;
        }

        var panel = new WrapPanel();
        panel.Children.Add(Choose("Wo die Mails liegen", 190, [new(RulePlace.Server, "Auf dem Server"), new(RulePlace.Archive, "Im Archiv")], scope.Place, value =>
        {
            scope.Place = value;
            changed(true);
        }));
        panel.Children.Add(ForAccounts(scope));
        panel.Children.Add(Choose("Ordner", 210, [new(RuleFolders.Inbox, "Posteingang"), new(RuleFolders.All, "Alle eigenen Ordner"), new(RuleFolders.Chosen, "Bestimmte Ordner")], scope.Folders, value =>
        {
            scope.Folders = value;
            changed(true);
        }));
        if (scope.Folders == RuleFolders.Chosen)
        {
            panel.Children.Add(Text("Ordner, mit Komma getrennt", 260, RuleText.Join(scope.ChosenFolders), value => scope.ChosenFolders = RuleText.Split(value)));
            var below = new CheckBox { Content = "mit Unterordnern", IsChecked = scope.WithSubfolders, Margin = s_gap, VerticalAlignment = VerticalAlignment.Center };
            below.Checked += (_, _) => Set(true);
            below.Unchecked += (_, _) => Set(false);
            panel.Children.Add(below);

            void Set(bool value)
            {
                scope.WithSubfolders = value;
                changed(false);
            }
        }

        return panel;
    }

    /// <summary>A button with a list to tick, so that many accounts have room.</summary>
    private Grid ForAccounts(RuleScope scope)
    {
        var button = new ToggleButton { MinWidth = 180, Margin = s_gap, Padding = new Thickness(12, 0, 12, 0) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "MaterialDesignOutlinedButton");
        var list = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
        var hint = new TextBlock { Text = "Ohne Haken gilt die Regel für alle Konten.", Margin = new Thickness(0, 0, 0, 8) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "AnWaSoft.Text.Muted");
        list.Children.Add(hint);

        // An account that no longer exists stays visible, so that it can be removed.
        foreach (string identity in accounts.Select(a => a.Identity).Concat(scope.Accounts).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var box = new CheckBox { Content = AccountName(identity), IsChecked = scope.Accounts.Contains(identity, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 4, 0, 4) };
            box.Checked += (_, _) => Set(identity, true);
            box.Unchecked += (_, _) => Set(identity, false);
            list.Children.Add(box);
        }

        var card = new Card { Margin = new Thickness(8), Content = new ScrollViewer { MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        var popup = new Popup { PlacementTarget = button, StaysOpen = false, AllowsTransparency = true, Child = card };
        popup.Closed += (_, _) => button.IsChecked = false;
        button.Checked += (_, _) => popup.IsOpen = true;
        button.Unchecked += (_, _) => popup.IsOpen = false;
        Show();
        return new Grid { Children = { button, popup } };

        void Set(string identity, bool selected)
        {
            scope.Accounts.RemoveAll(a => a.Equals(identity, StringComparison.OrdinalIgnoreCase));
            if (selected)
            {
                scope.Accounts.Add(identity);
            }

            Show();
            changed(false);
        }

        void Show()
        {
            button.Content = scope.Accounts.Count switch { 0 => "Alle Konten", 1 => AccountName(scope.Accounts[0]), var count => $"{count} Konten" };
            AutomationProperties.SetName(button, $"Konten: {button.Content}");
        }
    }

    #endregion

    #region Conditions

    /// <summary>Prepares the form of a rule, in which a condition that is used several times has its fields only once.</summary>
    public void Start(Rule rule)
    {
        _rule = rule;
        _shown.Clear();
        _repeats.Clear();
    }

    /// <summary>The condition of a branch. An "and" or "or" at its input is shown without another frame around it.</summary>
    public FrameworkElement ForCondition(RuleGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return group is { Mode: RuleGroupMode.All, Items: [RuleGroup { Mode: not RuleGroupMode.None } inner] } ? ForItem(inner, group, isOutermost: true) : ForGroup(group, null);
    }

    private FrameworkElement ForItem(RuleCondition item, RuleGroup parent, bool isOutermost = false)
    {
        void Remove() => parent.Items.Remove(item);
        bool isShared = IsShared(item);
        if (!_shown.Add(item))
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            _repeats.Add((text, item));
            ShowRepeats();
            Button delete = Delete("Bedingung entfernen", Remove);
            DockPanel.SetDock(delete, Dock.Right);
            return new DockPanel { Children = { delete, text } };
        }

        FrameworkElement fields = item is RuleGroup group ? ForGroup(group, isOutermost ? null : parent) : ForCheck((RuleCheck)item, Remove);
        if (!isShared)
        {
            return fields;
        }

        var hint = new TextBlock { Text = "Wird mehrfach verwendet. Eine Änderung gilt überall.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "AnWaSoft.Text.Muted");
        return new StackPanel { Children = { hint, fields } };
    }

    private bool IsShared(RuleCondition condition) => _rule is not null && RuleGraph.TargetsOf(_rule, condition).Count > 1;

    private void ShowRepeats() => _repeats.ForEach(r => r.Text.Text = $"{RuleText.Describe(r.Condition)} (dieselbe Bedingung wie oben)");

    private Border ForGroup(RuleGroup group, RuleGroup? parent)
    {
        // "None of these" is a "not" with an "or" before it; together they are one group here.
        RuleGroup? or = group is { Mode: RuleGroupMode.None, Items: [RuleGroup { Mode: RuleGroupMode.Any } first] } && !IsShared(first) ? first : null;
        List<RuleCondition> items = or?.Items ?? group.Items;
        var rows = new StackPanel();
        var head = new WrapPanel();
        head.Children.Add(Choose("Verknüpfung", 210, [.. Enum.GetValues<RuleGroupMode>().Select(m => new Choice<RuleGroupMode>(m, RuleText.Name(m)))], group.Mode, value =>
        {
            (group.Mode, group.Items) = (value, items);
            changed(true);
        }));
        if (parent is not null)
        {
            head.Children.Add(Delete("Gruppe entfernen", () => parent.Items.Remove(group)));
        }

        rows.Children.Add(head);
        foreach (RuleCondition item in items)
        {
            if (item != items[0])
            {
                rows.Children.Add(Separator(group.Mode));
            }

            rows.Children.Add(ForItem(item, or ?? group));
        }

        var commands = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        Button add = Command("+ Bedingung", () => { });
        add.Click += (_, _) => ChooseProperty(add, property => Add(RuleCheck.For(property)));
        commands.Children.Add(add);
        commands.Children.Add(Command("+ Gruppe", () => Add(new RuleGroup { Mode = RuleGroupMode.Any, Items = [new RuleCheck()] })));
        rows.Children.Add(commands);

        // Every group has its own frame, so that groups next to each other do not look like one inside the other.
        var border = new Border { Child = rows, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 8, 2), Margin = new Thickness(0, 0, 0, 4) };
        border.SetResourceReference(Border.BorderBrushProperty, BrushOf(group.Mode));
        return border;

        void Add(RuleCondition item)
        {
            items.Add(item);
            changed(true);
        }
    }

    /// <summary>The colour that stands for the way the conditions of a group are joined.</summary>
    public static string BrushOf(RuleGroupMode mode) => mode switch
    {
        RuleGroupMode.All => "AnWaSoft.Brush.Primary",
        RuleGroupMode.Any => "AnWaSoft.Brush.Accent",
        _ => "AnWaSoft.Brush.Status.Error",
    };

    /// <summary>A line with the word that joins two conditions of a group.</summary>
    private static DockPanel Separator(RuleGroupMode mode)
    {
        var word = new TextBlock { Text = RuleText.WordOf(mode), FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        word.SetResourceReference(TextBlock.FontSizeProperty, "AnWaSoft.FontSize.Caption");
        var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
        line.SetResourceReference(Border.BackgroundProperty, "AnWaSoft.Brush.TextMuted");
        line.Opacity = 0.5;
        return new DockPanel { Margin = new Thickness(0, 6, 0, 6), Children = { word, line } };
    }

    /// <summary>The fields of a test; <paramref name="remove"/> is null where the block is deleted elsewhere.</summary>
    public FrameworkElement ForCheck(RuleCheck check, Action? remove)
    {
        ArgumentNullException.ThrowIfNull(check);
        var row = new WrapPanel();
        row.Children.Add(Choose("Merkmal", 190, [.. RuleCheck.Properties.Select(p => new Choice<RuleProperty>(p, RuleText.Name(p)))], check.Property, value =>
        {
            check.ChangeTo(value);
            changed(true);
        }));
        if (check.Property == RuleProperty.Header)
        {
            row.Children.Add(Text("Name der Kopfzeile", 170, check.Header ?? string.Empty, value => check.Header = value.Trim()));
        }

        if (check.Property != RuleProperty.Date)
        {
            row.Children.Add(Choose("Vergleich", check.HasValues ? 160 : 140, [.. RuleCheck.TestsFor(check.Property).Select(t => new Choice<RuleTest>(t, RuleText.Name(t)))], check.Test, value =>
            {
                check.Test = value;
                check.NumberTo = null;
                changed(true);
            }));
        }

        if (check.HasValues)
        {
            row.Children.Add(Text("Suchtexte, mit Komma getrennt", 300, RuleText.Join(check.Values), value => check.Values = RuleText.Split(value)));
        }
        else if (check.HasNumber)
        {
            string unit = check.Property == RuleProperty.Age ? "Tage" : "MB";
            bool isRange = check.Test == RuleTest.Between;
            row.Children.Add(Number(isRange ? $"von {unit}" : unit, check.Number, value => check.Number = value));
            if (isRange)
            {
                row.Children.Add(Number($"bis {unit}", check.NumberTo, value => check.NumberTo = value));
            }
        }
        else if (check.Property == RuleProperty.Date)
        {
            row.Children.Add(Day("Von", check.From, value => check.From = value));
            row.Children.Add(Day("Bis", check.To, value => check.To = value));
        }

        if (remove is not null)
        {
            row.Children.Add(Delete("Bedingung entfernen", remove));
        }

        return row;
    }

    #endregion

    #region Actions

    /// <summary>The fields of an action; <paramref name="remove"/> is null where the block is deleted elsewhere.</summary>
    public FrameworkElement ForAction(RuleAction action, RulePlace place, Action? remove)
    {
        ArgumentNullException.ThrowIfNull(action);
        var row = new WrapPanel();
        row.Children.Add(Choose("Aktion", 210, [.. KindsFor(place, action.Kind).Select(k => new Choice<RuleActionKind>(k, RuleText.Name(k)))], action.Kind, value =>
        {
            action.Kind = value;
            if (value != RuleActionKind.Move)
            {
                action.Account = null;
            }

            changed(true);
        }));
        if (action.HasFolder)
        {
            row.Children.Add(Folder(action));
        }

        if (action.Kind == RuleActionKind.Move && accounts.Count > 1)
        {
            Choice<string?>[] targets = [new(null, "gleiches Konto"), .. accounts.Select(a => new Choice<string?>(a.Identity, a.Name))];
            row.Children.Add(Choose("Zielkonto", 180, action.Account is { } other && !targets.Any(t => t.Value == other) ? [.. targets, new(other, AccountName(other))] : targets, action.Account, value =>
            {
                action.Account = value;
                changed(false);
            }));
        }

        if (remove is not null)
        {
            row.Children.Add(Delete("Aktion entfernen", remove));
        }

        return row;
    }

    private static IEnumerable<RuleActionKind> KindsFor(RulePlace place, RuleActionKind current) =>
        RuleAction.KindsFor(place).Append(current).Distinct();

    private ComboBox Folder(RuleAction action)
    {
        var box = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, ItemsSource = folders, Text = action.Folder ?? string.Empty, Width = 260, Margin = s_gap };
        Name(box, action.Kind == RuleActionKind.Archive ? "Zielordner, leer: wie auf dem Server" : "Zielordner");
        box.SetResourceReference(FrameworkElement.StyleProperty, "MaterialDesignFloatingHintComboBox");
        box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) =>
        {
            string? folder = ((TextBox)e.OriginalSource).Text.Trim() is { Length: > 0 } text ? text : null;
            if (folder != action.Folder)
            {
                action.Folder = folder;
                changed(false);
            }
        }));
        return box;
    }

    #endregion

    #region Fields

    public static ComboBox Choose<T>(string name, double width, IReadOnlyList<Choice<T>> choices, T selected, Action<T> choose)
    {
        var box = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, selected)), Width = width, Margin = s_gap, HorizontalAlignment = HorizontalAlignment.Left };
        Name(box, name);
        box.SetResourceReference(FrameworkElement.StyleProperty, "MaterialDesignFloatingHintComboBox");
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is Choice<T> choice)
            {
                choose(choice.Value);
            }
        };
        return box;
    }

    private TextBox Text(string name, double width, string value, Action<string> write)
    {
        var box = new TextBox { Text = value, Width = width, Margin = s_gap };
        Name(box, name);
        box.SetResourceReference(FrameworkElement.StyleProperty, "MaterialDesignFloatingHintTextBox");
        box.TextChanged += (_, _) =>
        {
            write(box.Text);
            ShowRepeats();
            changed(false);
        };
        return box;
    }

    private TextBox Number(string name, double? value, Action<double?> write) => Text(name, 90, value?.ToString("0.######", s_german) ?? string.Empty,
        text => write(double.TryParse(text, NumberStyles.AllowDecimalPoint, s_german, out double number) ? number : null));

    private DatePicker Day(string name, DateOnly? value, Action<DateOnly?> write)
    {
        var box = new DatePicker { SelectedDate = value?.ToDateTime(TimeOnly.MinValue), Width = 130, Margin = s_gap, Language = System.Windows.Markup.XmlLanguage.GetLanguage(s_german.Name) };
        Name(box, name);
        box.SetResourceReference(FrameworkElement.StyleProperty, "MaterialDesignFloatingHintDatePicker");
        box.SelectedDateChanged += (_, _) =>
        {
            write(box.SelectedDate is { } date ? DateOnly.FromDateTime(date) : null);
            ShowRepeats();
            changed(false);
        };
        return box;
    }

    /// <summary>Opens a menu with everything that a condition can test.</summary>
    public static void ChooseProperty(Button button, Action<RuleProperty> choose)
    {
        ArgumentNullException.ThrowIfNull(button);
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (RuleProperty property in RuleCheck.Properties)
        {
            var item = new MenuItem { Header = RuleText.Name(property) };
            item.Click += (_, _) => choose(property);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    public static Button Command(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 6), Padding = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        button.SetResourceReference(FrameworkElement.StyleProperty, "MaterialDesignFlatButton");
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A small button with a cross.</summary>
    public Button Delete(string name, Action remove)
    {
        var button = new Button { Content = new PackIcon { Kind = PackIconKind.Close, Width = 18, Height = 18 }, Width = 32, Height = 32, ToolTip = name, Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        button.SetResourceReference(FrameworkElement.StyleProperty, "MaterialDesignIconButton");
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) =>
        {
            remove();
            changed(true);
        };
        return button;
    }

    private static void Name(Control control, string name)
    {
        HintAssist.SetHint(control, name);
        AutomationProperties.SetName(control, name);
    }

    #endregion
}
