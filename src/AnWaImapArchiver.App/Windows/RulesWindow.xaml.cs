using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using AnWaImapArchiver.Controls;
using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.Help;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using MaterialDesignThemes.Wpf;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AnWaImapArchiver.Windows;

/// <summary>Mails for a dry run: those of a mailbox, or of all when <c>Identity</c> is null.</summary>
public sealed record RuleSource(string Name, RulePlace Place, string? Identity)
{
    public override string ToString() => Name;
}

/// <summary>
/// Edits the rules in the form, as a graph or as code, shows what they would do and carries out what the user has seen.
/// Every change is saved shortly afterwards. With a <see cref="FilterStore"/> it edits the filters of the mail list
/// instead, which have no dry run.
/// </summary>
public partial class RulesWindow : ChromeWindow
{
    private readonly MainViewModel _model;
    private readonly RuleStore _store;
    private readonly IReadOnlyList<PlannedFolder> _structure;
    private readonly IReadOnlyList<Rule> _templates;
    private readonly ILogger _logger;
    private readonly RuleEditor _editor;
    private readonly ObservableCollection<RuleRow> _rows;
    private readonly DispatcherTimer _saving = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly HashSet<MailAccount> _changed = [];
    private CancellationTokenSource? _operation;
    private RulePlan? _plan;
    private bool _updating;
    private bool _unsaved;

    /// <param name="selected">The rule to show first.</param>
    /// <param name="templates">The rules that can become a filter.</param>
    public RulesWindow(MainViewModel model, RuleStore store, IReadOnlyList<Rule> rules, IReadOnlyList<PlannedFolder> structure, ILogger logger, string? selected = null, IReadOnlyList<Rule>? templates = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        _templates = templates ?? [];
        _model = model;
        _store = store;
        _structure = structure;
        _logger = logger;
        InitializeComponent();
        if (store.HoldsFilters)
        {
            NameFilters();
        }

        // The graph needs room; the window stays inside the screen.
        Width = Math.Clamp(SystemParameters.WorkArea.Width * 0.9, Width, 1800);
        Height = Math.Clamp(SystemParameters.WorkArea.Height * 0.9, Height, 1100);
        _editor = new RuleEditor(model.GetRuleFolders(rules, structure), model.RuleTargets, rebuild => OnEdited(rebuild));
        _rows = [.. rules.Select(CreateRow)];
        RuleList.ItemsSource = _rows;
        SourceBox.ItemsSource = (RuleSource[])[new("Alle Konten – Server", RulePlace.Server, null), .. model.Accounts.Select(a => new RuleSource($"{a.Name} – Server", RulePlace.Server, a.Identity)),
            .. model.Archive is null ? [] : model.ArchiveAccounts.Select(a => new RuleSource($"{a.Name} – Archiv", RulePlace.Archive, a.Identity)).Prepend(new RuleSource("Alle Konten – Archiv", RulePlace.Archive, null))];
        SourceBox.SelectedIndex = 0;
        _saving.Tick += (_, _) => Save();
        RefreshRows();
        RuleList.SelectedItem = _rows.FirstOrDefault(r => r.Rule.Id == selected) ?? _rows.FirstOrDefault();
        ShowRule();
    }

    /// <summary>Accounts whose mails on the server were changed by a run.</summary>
    public IReadOnlyCollection<MailAccount> ChangedAccounts => _changed;

    /// <summary>The filter that the user wants to apply to the mail list, or null.</summary>
    public string? AppliedFilter { get; private set; }

    private bool IsForFilters => _store.HoldsFilters;

    private string FileFilter => IsForFilters ? "Filter (*.json)|*.json|Filter als Code (*.py)|*.py" : "Regeln (*.json)|*.json|Regeln als Code (*.py)|*.py";

    /// <summary>The rules in their order, as the user has left them.</summary>
    public IEnumerable<Rule> Rules => _rows.Select(r => r.Rule);

    private RuleRow? Selected => RuleList.SelectedItem as RuleRow;

    private RuleRow CreateRow(Rule rule) => new(rule, () => OnEdited(false));

    /// <summary>Turns the window for rules into one for filters.</summary>
    private void NameFilters()
    {
        Title = "Filter";
        HelpContext.SetTopic(this, "erweiterter-filter");
        AddButton.Content = "Neuer Filter";
        TemplateButton.Visibility = ApplyButton.Visibility = Visibility.Visible;
        TemplateButton.IsEnabled = _templates.Count > 0;
        PlanTab.Visibility = UpButton.Visibility = DownButton.Visibility = Visibility.Collapsed;
        EmptyText.Text = "Noch keine Filter. Mit „Neuer Filter“ beginnen, einen aus einer Regel machen oder Filter importieren.";
        AutomationProperties.SetName(RuleList, "Filter");
        Name(CopyButton, "Filter verdoppeln");
        Name(DeleteButton, "Filter löschen");
        AutomationProperties.SetName(NameBox, "Name des Filters");
        HintAssist.SetHint(NameBox, "Name des Filters");
        CodeView.ShowsFilters = true;

        static void Name(Button button, string name)
        {
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_operation is not null)
        {
            // The window stays until the run has stopped and shows what was done.
            _operation.Cancel();
            e.Cancel = true;
        }
        else if (IsCodeUnfinished("Er geht beim Schließen verloren.", "Schließen"))
        {
            e.Cancel = true;
        }
        else if (!Save())
        {
            e.Cancel = !MessageDialog.Confirm(this, "Die letzte Änderung konnte nicht gespeichert werden. Trotzdem schließen?", Title, "Schließen", "Zurück", StatusKind.Warning);
        }

        if (e.Cancel)
        {
            AppliedFilter = null;
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// Takes over the code that was just typed. When code of a rule has a mistake, asks whether to go on without it; true
    /// means that the user wants to correct it first.
    /// </summary>
    private bool IsCodeUnfinished(string consequence, string goOn)
    {
        CodeView.Commit();
        if (CodeView.Unfinished is not { } rule || _rows.FirstOrDefault(r => r.Rule == rule) is not { } row
            || MessageDialog.Confirm(this, $"Der geänderte Code {(IsForFilters ? "des Filters" : "der Regel")} „{row.Name}“ hat noch einen Fehler und ist nicht übernommen. {consequence}", Title, goOn, "Zum Code", StatusKind.Warning))
        {
            return false;
        }

        RuleList.SelectedItem = row;
        Tabs.SelectedItem = CodeTab;
        return true;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnStopClick(object sender, RoutedEventArgs e) => _operation?.Cancel();

    #region Rules

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        RulePlace place = IsForFilters ? RulePlace.View : RulePlace.Server;
        Insert(_rows.Count, [new Rule { Name = IsForFilters ? "Neuer Filter" : "Neue Regel", IsEnabled = !IsForFilters, Scope = new RuleScope { Place = place }, Steps = [RuleFormView.NewBranch()] }]);
        ((RuleBranch)Selected!.Rule.Steps[0]).Then.Add(new RuleAction { Kind = RuleAction.KindsFor(place)[0] });
        OnEdited(true);
        Tabs.SelectedItem = Tabs.SelectedItem == PlanTab ? FormTab : Tabs.SelectedItem;
        NameBox.Focus();
        NameBox.SelectAll();
    }

    /// <summary>Lists the rules; the chosen one is added as a filter.</summary>
    private void OnTemplateClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = TemplateButton, Placement = PlacementMode.Bottom };
        foreach (Rule rule in _templates)
        {
            // As a header text an underscore would mark an access key.
            var item = new MenuItem { Header = new TextBlock { Text = rule.Name } };
            AutomationProperties.SetName(item, rule.Name);
            item.Click += (_, _) => Insert(_rows.Count, [MailFilter.FromRule(rule)]);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        CodeView.Commit();
        if (Selected is { } row && MailFilter.IsUsable(row.Rule))
        {
            AppliedFilter = row.Rule.Id;
            Close();
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        CodeView.Commit();
        if (Selected is { } row)
        {
            Insert(_rows.IndexOf(row) + 1, [RuleStore.Duplicate(row.Rule)]);
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || !MessageDialog.Confirm(this, $"{(IsForFilters ? "Filter" : "Regel")} „{row.Name}“ löschen? An den Mails ändert sich nichts.", Title, "Löschen", "Abbrechen", StatusKind.Warning))
        {
            return;
        }

        int index = _rows.IndexOf(row);
        _rows.Remove(row);
        CodeView.Forget(row.Rule);
        RuleList.SelectedIndex = Math.Min(index, _rows.Count - 1);
        OnEdited(true);
    }

    private void OnUpClick(object sender, RoutedEventArgs e) => Move(-1);

    private void OnDownClick(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int by)
    {
        int index = RuleList.SelectedIndex;
        if (index >= 0 && index + by >= 0 && index + by < _rows.Count)
        {
            _rows.Move(index, index + by);
            RuleList.SelectedIndex = index + by;
            OnEdited(false);
        }
    }

    private void Insert(int index, IReadOnlyList<Rule> rules)
    {
        for (int i = 0; i < rules.Count; i++)
        {
            _rows.Insert(index + i, CreateRow(rules[i]));
        }

        RuleList.SelectedIndex = index;
        RuleList.ScrollIntoView(RuleList.SelectedItem);
        OnEdited(true);
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        string title = IsForFilters ? "Filter importieren" : "Regeln importieren";
        var dialog = new OpenFileDialog { Title = title, Filter = (IsForFilters ? "Filter" : "Regeln") + " und Code (*.json;*.py)|*.json;*.py|" + FileFilter };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            List<Rule> rules = RuleStore.Import(dialog.FileName, IsForFilters);
            string names = string.Join(Environment.NewLine, rules.Take(15).Select(r => $"• {r.Name}")) + (rules.Count > 15 ? $"{Environment.NewLine}… und {rules.Count - 15} weitere" : string.Empty);
            if (rules.Count == 0)
            {
                MessageDialog.Show(this, $"Die Datei enthält keine {(IsForFilters ? "Filter" : "Regeln")}.", title);
            }
            else if (MessageDialog.Confirm(this, $"{Count(rules.Count)} hinzufügen?{(IsForFilters ? string.Empty : " Sie sind zuerst ausgeschaltet.")}{Environment.NewLine}{Environment.NewLine}{names}", title, "Hinzufügen", "Abbrechen"))
            {
                Insert(_rows.Count, rules);
            }
        }
        catch (Exception ex) when (ex is RuleException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Rules could not be imported.");
            MessageDialog.Show(this, ex.Message, title, StatusKind.Error);
        }
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        string title = IsForFilters ? "Filter exportieren" : "Regeln exportieren";
        if (IsCodeUnfinished("Exportiert wird, was gespeichert ist.", "Exportieren"))
        {
            return;
        }

        // The chosen type adds the extension; in the code view code comes first.
        var dialog = new SaveFileDialog { Title = title, Filter = FileFilter, FilterIndex = Tabs.SelectedItem == CodeTab ? 2 : 1, FileName = IsForFilters ? "Filter" : "Regeln", DefaultExt = Tabs.SelectedItem == CodeTab ? "py" : "json" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            RuleStore.Export(dialog.FileName, [.. _rows.Select(r => r.Rule)], IsForFilters);
            MessageDialog.Show(this, $"{Count(_rows.Count)} exportiert.", title, StatusKind.Ok);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The rules could not be exported.");
            MessageDialog.Show(this, ex.Message, title, StatusKind.Error);
        }
    }

    private void OnRuleSelected(object sender, SelectionChangedEventArgs e) => ShowRule();

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (!_updating && Selected is { } row)
        {
            row.Rule.Name = NameBox.Text.Trim();
            OnEdited(false);
        }
    }

    /// <summary>After a change of the rules. <paramref name="rebuild"/> is true when fields or blocks are different.</summary>
    private void OnEdited(bool rebuild)
    {
        ScheduleSave();
        ForgetPlan("Die Regeln wurden geändert. Bitte den Probelauf wiederholen.");
        RefreshRows();
        ShowProblems();
        if (rebuild)
        {
            // The field that reports the change is replaced, so it has to finish first.
            Dispatcher.BeginInvoke(RebuildAndKeepFocus, DispatcherPriority.Input);
        }
        else if (Tabs.SelectedItem == GraphTab)
        {
            GraphView.RefreshTexts();
        }
        else if (Tabs.SelectedItem == CodeTab)
        {
            CodeView.Show(Selected?.Rule, OnCodeChanged);
        }
    }

    private void OnCodeChanged()
    {
        ShowName();
        OnEdited(false);
    }

    private void RefreshRows()
    {
        foreach (RuleRow row in _rows)
        {
            row.Refresh(_plan is null || !row.IsEnabled || row.Rule.Scope.Place != _plan.Place ? null : _plan.Mails.Count(m => m.Decision.Rule?.Id == row.Rule.Id));
        }

        int index = RuleList.SelectedIndex;
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = _rows.Count > 0;
        CopyButton.IsEnabled = DeleteButton.IsEnabled = index >= 0;
        ApplyButton.IsEnabled = Selected is { ProblemText: null };
        UpButton.IsEnabled = index > 0;
        DownButton.IsEnabled = index >= 0 && index < _rows.Count - 1;
    }

    private void ShowRule()
    {
        ShowName();
        RefreshRows();
        ShowProblems();
        ShowView();
    }

    private void ShowName()
    {
        _updating = true;
        NameBox.Text = Selected?.Rule.Name ?? string.Empty;
        NameBox.IsEnabled = Selected is not null;
        _updating = false;
    }

    private void ShowProblems() => ProblemText.Text = GraphProblemText.Text = CodeProblemText.Text = Selected?.ProblemText ?? string.Empty;

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // Lists inside a tab send the same event.
        if (e.OriginalSource == Tabs && _editor is not null)
        {
            ShowView();
        }
    }

    private void OnGraphExpanded(object? sender, EventArgs e) => ShowList();

    private void ShowList()
    {
        bool isHidden = Tabs.SelectedItem == GraphTab && GraphView.IsExpanded;
        ListPanel.Visibility = isHidden ? Visibility.Collapsed : Visibility.Visible;
        (ListColumn.Width, ListGap.Width) = isHidden ? (new GridLength(0), new GridLength(0)) : (new GridLength(300), new GridLength(24));
    }

    private void ShowView()
    {
        ShowList();
        if (Tabs.SelectedItem != CodeTab)
        {
            CodeView.Commit();
        }

        // The button carries out what the dry run shows, so it is only there next to it.
        RunButton.Visibility = Tabs.SelectedItem == PlanTab ? Visibility.Visible : Visibility.Collapsed;
        if (Tabs.SelectedItem == FormTab)
        {
            FormView.Show(Selected?.Rule, _editor, () => OnEdited(true));
        }
        else if (Tabs.SelectedItem == GraphTab)
        {
            GraphView.Show(Selected?.Rule, _editor, () => OnEdited(true), ScheduleSave);
        }
        else if (Tabs.SelectedItem == CodeTab)
        {
            CodeView.Show(Selected?.Rule, OnCodeChanged);
        }
    }

    /// <summary>Builds the fields again; the keyboard stays at the field with the same name and position.</summary>
    private void RebuildAndKeepFocus()
    {
        DependencyObject view = Tabs.SelectedItem == GraphTab ? GraphView : FormView;
        string? name = null;
        int position = -1;
        if (FocusManager.GetFocusedElement(this) is Control focused)
        {
            name = AutomationProperties.GetName(focused);
            position = name.Length == 0 ? -1 : Named(view, name).ToList().IndexOf(focused);
        }

        ShowView();
        if (position >= 0)
        {
            UpdateLayout();
            Named(view, name!).ElementAtOrDefault(position)?.Focus();
        }

        static IEnumerable<Control> Named(DependencyObject parent, string name)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is Control control && AutomationProperties.GetName(control) == name)
                {
                    yield return control;
                }

                foreach (Control inner in Named(child, name))
                {
                    yield return inner;
                }
            }
        }
    }

    private void ScheduleSave()
    {
        _unsaved = true;
        _saving.Stop();
        _saving.Start();
    }

    private bool Save()
    {
        _saving.Stop();
        if (!_unsaved)
        {
            return true;
        }

        try
        {
            _store.Save([.. _rows.Select(r => r.Rule)]);
            _unsaved = false;
            SelectionText.Text = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The rules could not be saved.");
            SelectionText.Text = $"Die {(IsForFilters ? "Filter" : "Regeln")} konnten nicht gespeichert werden: {ex.Message}";
            return false;
        }
    }

    #endregion

    #region Dry run

    private async void OnPlanClick(object sender, RoutedEventArgs e)
    {
        if (SourceBox.SelectedItem is not RuleSource source || IsCodeUnfinished("Der Probelauf nimmt die Regel, wie sie gespeichert ist.", "Probelauf starten") || !Save())
        {
            return;
        }

        Rule[] rules = [.. _rows.Select(r => r.Rule)];
        if (!rules.Any(r => r.IsEnabled && r.Scope.Place == source.Place))
        {
            ForgetPlan(string.Empty);
            ShowState(StatusKind.Warning, source.Place == RulePlace.Server ? "Es ist keine Regel für den Server eingeschaltet." : "Es ist keine Regel für das Archiv eingeschaltet.");
            return;
        }

        ForgetPlan(string.Empty);
        var progress = new Progress<ArchiveProgress>(p => ShowProgress($"{p.Folder}: {p.Done:N0} von {p.Total:N0} Mails (Ordner {p.FolderNumber} von {p.FolderCount})"));
        await WorkAsync("Der Probelauf liest die Mails …", "Der Probelauf wurde abgebrochen.", async cancellation =>
        {
            RulePlan plan = await _model.PlanRulesAsync(rules, source.Place, source.Identity, _structure, progress, cancellation);
            return () => ShowPlan(plan);
        });
    }

    private void ShowPlan(RulePlan plan)
    {
        _plan = plan;
        PlannedMail[] changes = [.. plan.Mails.Where(m => m.State == PlannedState.Change)];
        var tiles = new List<PlanTile> { new("Alle Änderungen", "Mails, an denen sich etwas ändert", changes) };
        tiles.AddRange(plan.Rules.Select(r => new PlanTile(r.Name, $"Mails der Regel „{r.Name}“", [.. plan.Mails.Where(m => m.Decision.Rule == r)])));
        AddOptional("Mehrere Regeln passen", "Die oberste Regel gewinnt", m => m.Decision.Others.Count > 0);
        AddOptional("Unklar", "Nicht alles ist bekannt; diese Mails bleiben unberührt", m => m.State == PlannedState.Unclear);
        AddOptional("Nicht möglich", "Zum Beispiel, weil ein Zielordner fehlt; diese Mails bleiben unberührt", m => m.State == PlannedState.Blocked);
        AddOptional("Ohne Regel", "Diese Mails bleiben, wo sie sind", m => m.State == PlannedState.NoRule);
        int blocked = plan.Mails.Count(m => m.State is PlannedState.Blocked or PlannedState.Unclear);
        string[] hints = [.. plan.Mails.Where(m => m.State == PlannedState.Blocked).Select(m => m.Hint!).Distinct().Take(5)];
        ShowState(plan.Problems.Count + blocked > 0 ? StatusKind.Warning : StatusKind.Ok, string.Join(Environment.NewLine,
            new[] { $"{Format.Mails(plan.Mails.Count)} geprüft, bei {changes.Length:N0} ändert sich etwas. Bis jetzt wurde nichts geändert." }.Concat(plan.Problems).Concat(hints)));
        PlanPanel.Visibility = Visibility.Visible;
        TileList.ItemsSource = tiles;
        TileList.SelectedIndex = 0;
        RefreshRows();

        void AddOptional(string name, string hint, Func<PlannedMail, bool> matches)
        {
            PlannedMail[] mails = [.. plan.Mails.Where(matches)];
            if (mails.Length > 0)
            {
                tiles.Add(new PlanTile(name, hint, mails));
            }
        }
    }

    private void ForgetPlan(string text)
    {
        if (_plan is null)
        {
            return;
        }

        _plan = null;
        PlanPanel.Visibility = Visibility.Collapsed;
        TileList.ItemsSource = null;
        MailGrid.ItemsSource = null;
        RunButton.IsEnabled = false;
        RunButton.Content = "Ausführen…";
        SelectionText.Text = string.Empty;
        ShowState(StatusKind.Neutral, text);
    }

    private PlannedMail[] ToRun => TileList.SelectedItem is PlanTile tile ? [.. tile.Mails.Where(m => m.State == PlannedState.Change)] : [];

    private void OnTileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (TileList.SelectedItem is not PlanTile tile)
        {
            return;
        }

        MailGrid.ItemsSource = tile.Mails.Select(m => new PlannedMailRow(m, _editor.AccountName)).ToArray();
        ReasonText.Text = "Eine Mail anklicken, um den Grund zu sehen.";
        int count = ToRun.Length;
        RunButton.IsEnabled = count > 0;
        RunButton.Content = count == 0 ? "Ausführen…" : $"{Format.Mails(count)} ausführen…";
        SelectionText.Text = count == 0 ? string.Empty : $"{tile.Name}: {Describe(ToRun)}";
    }

    private void OnMailSelected(object sender, SelectionChangedEventArgs e)
    {
        var row = MailGrid.SelectedItem as PlannedMailRow;
        WayButton.IsEnabled = row?.Mail.Decision.Rule is not null;
        if (row is not null)
        {
            ReasonText.Text = row.Reason;
        }
    }

    private void OnWayClick(object sender, RoutedEventArgs e)
    {
        if (_plan is null || MailGrid.SelectedItem is not PlannedMailRow { Mail: { Decision.Rule: { } rule } mail } || _rows.FirstOrDefault(r => r.Rule.Id == rule.Id) is not { } row)
        {
            return;
        }

        RuleList.SelectedItem = row;
        Tabs.SelectedItem = GraphTab;
        ShowView();
        GraphView.ShowWay(mail.Decision, $"Weg der Mail „{mail.Facts.Subject}“");
    }

    private static string Describe(IReadOnlyCollection<PlannedMail> mails) => string.Join(", ", mails.SelectMany(m => m.Actions.Select(a => a.Action.Kind).Distinct()).GroupBy(k => k).OrderBy(g => g.Key)
        .Select(g => $"{g.Count():N0} {g.Key switch
        {
            RuleActionKind.Move => "verschieben",
            RuleActionKind.Copy => "kopieren",
            RuleActionKind.Archive => "archivieren",
            RuleActionKind.Trash => "in den Papierkorb",
            RuleActionKind.Flag => "markieren",
            _ => "als gelesen markieren",
        }}"));

    #endregion

    #region Run

    private async void OnRunClick(object sender, RoutedEventArgs e)
    {
        PlannedMail[] mails = ToRun;
        if (_plan is not { } plan || mails.Length == 0)
        {
            return;
        }

        bool archives = mails.Any(m => m.Actions.Any(a => a.Action.Kind == RuleActionKind.Archive));
        string text = $"{Format.Mails(mails.Length)} {(plan.Place == RulePlace.Archive ? "im Archiv" : "auf dem Server")} bearbeiten: {Describe(mails)}?"
            + (archives ? $"{Environment.NewLine}{Environment.NewLine}Archivierte Mails werden erst vom Server gelöscht, wenn ihre vollständige Kopie geprüft ist." : string.Empty)
            + $"{Environment.NewLine}{Environment.NewLine}Mails, die sich seit dem Probelauf geändert haben, bleiben unberührt.";
        if (!MessageDialog.Confirm(this, text, "Regeln ausführen", "Ausführen", "Abbrechen", StatusKind.Warning))
        {
            return;
        }

        // The plan is used up, also when the run stops half way.
        ForgetPlan(string.Empty);
        RefreshRows();
        if (plan.Place == RulePlace.Server)
        {
            HashSet<string> identities = [.. mails.Select(m => m.Identity), .. mails.SelectMany(m => m.Actions).Select(a => a.Identity)];
            _changed.UnionWith(_model.Accounts.Where(a => identities.Contains(a.Identity)));
        }

        await WorkAsync("Die Regeln werden ausgeführt …", "Abgebrochen. Was bis dahin erledigt wurde, bleibt so.", async cancellation =>
        {
            RuleRunResult result = await _model.RunRulesAsync(plan.Place, mails, _structure, new Progress<string>(ShowProgress), cancellation);
            return () => ShowResult(result);
        });
    }

    private void ShowResult(RuleRunResult result)
    {
        var lines = new List<string> { result.Cancelled ? "Abgebrochen. Was bis dahin erledigt wurde, bleibt so." : "Die Regeln wurden ausgeführt." };
        foreach (RuleAccountResult account in result.Accounts)
        {
            lines.Add($"{_editor.AccountName(account.Identity)}: {MainViewModel.Describe(account)}" + (account.Skipped > 0 ? $"; {Format.Mails(account.Skipped)} übersprungen und unverändert" : string.Empty));
            lines.AddRange(account.Problems.Distinct().Select(p => "  " + p));
        }

        ShowState(result.IsComplete ? StatusKind.Ok : StatusKind.Warning, string.Join(Environment.NewLine, lines));
    }

    private async Task WorkAsync(string start, string cancelled, Func<CancellationToken, Task<Action>> work)
    {
        using var operation = new CancellationTokenSource();
        _operation = operation;
        ListPanel.IsEnabled = PlanOptions.IsEnabled = FormTab.IsEnabled = GraphTab.IsEnabled = CodeTab.IsEnabled = false;
        WorkProgress.Visibility = StopButton.Visibility = Visibility.Visible;
        ShowState(StatusKind.Neutral, start);
        Action? complete = null;
        try
        {
            complete = await work(operation.Token);
        }
        catch (OperationCanceledException)
        {
            complete = () => ShowState(StatusKind.Neutral, cancelled);
        }
        catch (Exception ex) when (ex is RuleException or MailException or ArchiveException or SqliteException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            _logger.LogError(ex, "The rules could not be applied.");
            complete = () => ShowState(StatusKind.Error, ex.Message);
        }
        finally
        {
            _operation = null;
            ListPanel.IsEnabled = PlanOptions.IsEnabled = FormTab.IsEnabled = GraphTab.IsEnabled = CodeTab.IsEnabled = true;
            WorkProgress.Visibility = StopButton.Visibility = Visibility.Collapsed;
        }

        complete();
    }

    private void ShowProgress(string text)
    {
        // Progress is posted; a late report must not overwrite the result.
        if (_operation is not null)
        {
            ShowState(StatusKind.Neutral, text);
        }
    }

    #endregion

    private void ShowState(StatusKind kind, string text)
    {
        StatusAssist.SetKind(StateText, kind);
        StateText.Text = text;
    }

    private string Count(int rules) => IsForFilters ? $"{rules:N0} Filter" : rules == 1 ? "1 Regel" : $"{rules:N0} Regeln";
}
