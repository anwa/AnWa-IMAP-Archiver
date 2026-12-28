using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using AnWaImapArchiver.Core.Rules;

using AnWaSoft.Design.Wpf.Status;

using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Indentation;
using ICSharpCode.AvalonEdit.Rendering;

namespace AnWaImapArchiver.Controls;

/// <summary>
/// A rule as code. Text without a mistake changes the rule shortly after typing; text with a mistake stays here until it
/// is corrected, and the rule keeps what it had.
/// </summary>
public sealed partial class RuleCodeView : UserControl
{
    private const string ActionTitle = "AKTIONEN";

    /// <summary>Code to click on: what it does, and the text.</summary>
    private static readonly (string Title, string[] Codes)[] s_parts =
    [
        ("ABLAUF", ["if mail.anhang:", "elif mail.kontakt:", "else:", "pass"]),
        ("VERKNÜPFEN", [" and ", " or ", "not "]),
        ("TEXTE DER MAIL", ["mail.absender.enthält(\"\")", "mail.empfänger.enthält(\"\")", "mail.betreff.enthält(\"\", \"\")", "mail.betreff.ist(\"\")", "mail.betreff.beginnt_mit(\"\")", "mail.text.enthält(\"\")",
            "mail.kopfzeile(\"X-Spam\").vorhanden", "mail.kopfzeile(\"X-Spam\").fehlt", "mail.kopfzeile(\"X-Spam\").enthält(\"\")"]),
        ("ZUSTAND DER MAIL", ["mail.anhang", "mail.ohne_anhang", "mail.ungelesen", "mail.gelesen", "mail.markiert", "mail.nicht_markiert", "mail.kontakt", "mail.kein_kontakt", "mail.archiviert", "mail.nicht_archiviert"]),
        ("GRÖSSE UND DATUM", ["mail.größe_mb > 10", "mail.größe_mb.zwischen(1, 5)", "mail.datum.zwischen(\"2026-01-01\", \"2026-12-31\")", "mail.datum.ab(\"2026-01-01\")", "mail.datum.bis(\"2026-12-31\")", "mail.alter_tage > 30", "mail.alter_tage.zwischen(7, 30)"]),
        (ActionTitle, ["verschieben(\"Ordner\")", "kopieren(\"Ordner\")", "archivieren()", "papierkorb()", "markieren()", "als_gelesen_markieren()", "behalten()"]),
    ];

    private readonly TextEditor _editor = new() { ShowLineNumbers = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 14, WordWrap = true, Padding = new Thickness(8), BorderThickness = new Thickness(0) };
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _discard;
    private readonly CodeColors _colors;
    private readonly ContentControl _parts = new() { Focusable = false };
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(700) };

    /// <summary>Texts with a mistake, and the code that the rule had when they were written.</summary>
    private readonly Dictionary<Rule, (string Text, string Before)> _drafts = [];

    private Rule? _rule;
    private Action? _changed;
    private bool _isLoading;
    private bool _isPending;

    public RuleCodeView()
    {
        Focusable = false;
        _colors = new CodeColors(this);
        _editor.Options.ConvertTabsToSpaces = true;
        _editor.Options.IndentationSize = 4;
        _editor.Options.EnableHyperlinks = _editor.Options.EnableEmailHyperlinks = false;
        _editor.TextArea.IndentationStrategy = new BlockIndentation();
        _editor.TextArea.TextView.LineTransformers.Add(_colors);
        _editor.SetResourceReference(ForegroundProperty, "MaterialDesign.Brush.Foreground");
        _editor.SetResourceReference(BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
        _editor.SetResourceReference(TextEditor.LineNumbersForegroundProperty, "AnWaSoft.Brush.TextMuted");
        AutomationProperties.SetName(_editor, "Code der Regel");
        _editor.TextChanged += (_, _) => OnTyped();
        _editor.LostKeyboardFocus += (_, _) => Commit();
        _typing.Tick += (_, _) => Commit();

        _state.SetResourceReference(StyleProperty, "AnWaSoft.StatusText");
        _state.Cursor = Cursors.Hand;
        _state.MouseLeftButtonUp += (_, _) => GoToMistake();
        Button format = RuleEditor.Command("Neu formatieren", Format);
        format.ToolTip = "Schreibt den Code in der einheitlichen Form. Kommentare fallen dabei weg.";
        _discard = RuleEditor.Command("Änderungen verwerfen", Discard);
        _discard.ToolTip = "Zeigt wieder die Regel, wie sie gespeichert ist";
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _discard, format } };
        DockPanel.SetDock(buttons, Dock.Right);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { buttons, _state } };

        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _editor, Padding = new Thickness(6) };
        frame.SetResourceReference(Border.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
        frame.SetResourceReference(Border.BorderBrushProperty, "MaterialDesign.Brush.Separator.Background");
        _parts.Content = CreateParts();
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { MinWidth = 300 }, new ColumnDefinition { Width = new GridLength(24) }, new ColumnDefinition { Width = new GridLength(340) } }, Children = { frame, _parts } };
        Grid.SetColumn(_parts, 2);
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Children = { top, grid } };
    }

    /// <summary>True when the view shows filters of the mail list, which have other actions.</summary>
    public bool ShowsFilters
    {
        get;
        set
        {
            field = value;
            _parts.Content = CreateParts();
            AutomationProperties.SetName(_editor, value ? "Code des Filters" : "Code der Regel");
            _discard.ToolTip = value ? "Zeigt wieder den Filter, wie er gespeichert ist" : "Zeigt wieder die Regel, wie sie gespeichert ist";
        }
    }

    /// <summary>The first rule whose text has a mistake, or null.</summary>
    public Rule? Unfinished => _drafts.Keys.FirstOrDefault();

    /// <summary>Shows a rule. <paramref name="changed"/> is called after its code has changed it.</summary>
    public void Show(Rule? rule, Action changed)
    {
        Commit();
        (_changed, IsEnabled) = (changed, rule is not null);
        if (rule is null)
        {
            _rule = null;
            Load(string.Empty);
            ShowState(null);
            return;
        }

        RuleGraph.Normalize(rule);
        string code = RuleCode.Write(rule);
        bool isOther = _rule != rule;
        _rule = rule;
        if (_drafts.TryGetValue(rule, out (string Text, string Before) draft))
        {
            if (WithoutSwitch(draft.Before) == WithoutSwitch(code))
            {
                if (isOther)
                {
                    Load(draft.Text);
                }

                ShowState(FindMistake());
                return;
            }

            // The rule was changed in another view, which would be lost by the old text.
            _drafts.Remove(rule);
            Load(code);
        }
        else if (isOther || !HasSameMeaning(code))
        {
            Load(code);
        }

        ShowState(null);
    }

    /// <summary>Takes over what was just typed, when it has no mistake.</summary>
    public void Commit()
    {
        _typing.Stop();
        if (!_isPending || _rule is not { } rule)
        {
            return;
        }

        _isPending = false;
        string before = RuleCode.Write(rule);
        try
        {
            bool isChanged = RuleCode.Apply(rule, _editor.Text);
            _drafts.Remove(rule);
            ShowState(null);
            if (isChanged)
            {
                _changed?.Invoke();
            }
        }
        catch (RuleCodeException ex)
        {
            _drafts[rule] = (_editor.Text, before);
            ShowState(ex);
        }
    }

    public void Forget(Rule rule) => _drafts.Remove(rule);

    /// <summary>Switching a rule on or off in the list must not cost the user an unfinished text.</summary>
    private static string WithoutSwitch(string code) => code.Replace("aktiv=True", "aktiv=False", StringComparison.Ordinal);

    private void OnTyped()
    {
        if (!_isLoading)
        {
            _isPending = true;
            _typing.Stop();
            _typing.Start();
        }
    }

    private bool HasSameMeaning(string code)
    {
        try
        {
            return RuleCode.Write(RuleCode.Read(_editor.Text, ShowsFilters)) == code;
        }
        catch (RuleCodeException)
        {
            return false;
        }
    }

    private RuleCodeException? FindMistake()
    {
        try
        {
            RuleCode.Read(_editor.Text, ShowsFilters);
            return null;
        }
        catch (RuleCodeException ex)
        {
            return ex;
        }
    }

    private void Load(string code)
    {
        _isLoading = true;
        _editor.Text = code;
        _editor.Document.UndoStack.ClearAll();
        _editor.ScrollToHome();
        _isLoading = _isPending = false;
    }

    private void Format()
    {
        Commit();
        if (_rule is { } rule && !_drafts.ContainsKey(rule))
        {
            Replace(RuleCode.Write(rule));
        }
        else
        {
            GoToMistake();
        }
    }

    private void Discard()
    {
        if (_rule is { } rule)
        {
            Replace(RuleCode.Write(rule));
            Commit();
        }
    }

    /// <summary>Replaces the text in one step that Ctrl+Z takes back.</summary>
    private void Replace(string code)
    {
        if (_editor.Text != code)
        {
            _editor.Document.Replace(0, _editor.Document.TextLength, code);
        }

        _editor.Focus();
    }

    private void ShowState(RuleCodeException? mistake)
    {
        _colors.WrongLine = mistake?.Line ?? 0;
        _state.Text = mistake is not null ? $"{mistake.Message} {(ShowsFilters ? "Der Filter" : "Die Regel")} ist noch unverändert." : _rule is null ? string.Empty : "Der Code ist in Ordnung und übernommen.";
        StatusAssist.SetKind(_state, mistake is null ? StatusKind.Ok : StatusKind.Error);
        _state.ToolTip = mistake is null ? null : "Anklicken springt zur Zeile";
        _discard.Visibility = mistake is null ? Visibility.Collapsed : Visibility.Visible;
        _editor.TextArea.TextView.Redraw();
    }

    private void GoToMistake()
    {
        if (_colors.WrongLine is var line and > 0 && line <= _editor.Document.LineCount)
        {
            _editor.CaretOffset = _editor.Document.GetLineByNumber(line).EndOffset;
            _editor.ScrollToLine(line);
            _editor.Focus();
        }
    }

    private ScrollViewer CreateParts()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        panel.Children.Add(Text("Anklicken fügt den Code an der Schreibmarke ein. Die Schreibweise ist Python; der Code wird nur gelesen und nie als Programm ausgeführt.", "AnWaSoft.Text.Muted"));
        foreach ((string title, string[] codes) in s_parts.Select(p => ShowsFilters && p.Title == ActionTitle ? (p.Title, ["anzeigen()"]) : p))
        {
            panel.Children.Add(Text(title, "AnWaSoft.Text.Muted"));
            foreach (string code in codes)
            {
                Button button = RuleEditor.Command(code.Trim(), () => Insert(code));

                // As plain text an underscore would mark an access key.
                button.Content = new TextBlock { Text = code.Trim() };
                AutomationProperties.SetName(button, code.Trim());
                button.FontFamily = _editor.FontFamily;
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.Height = 26;
                button.Padding = new Thickness(6, 0, 6, 0);
                panel.Children.Add(button);
            }
        }

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = panel };

        static TextBlock Text(string text, string style)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 8, 0, 4) };
            block.SetResourceReference(StyleProperty, style);
            return block;
        }
    }

    /// <summary>Inserts code; the caret goes between the first quotation marks.</summary>
    private void Insert(string code)
    {
        int start = _editor.SelectionStart;
        _editor.Document.Replace(start, _editor.SelectionLength, code);
        int quote = code.IndexOf('"', StringComparison.Ordinal);
        int end = quote < 0 ? -1 : code.IndexOf('"', quote + 1);
        _editor.Select(start + (quote < 0 ? code.Length : quote + 1), quote < 0 ? 0 : end - quote - 1);
        _editor.Focus();
    }

    /// <summary>A new line starts below the one before, and further in after a colon.</summary>
    private sealed class BlockIndentation : IIndentationStrategy
    {
        public void IndentLine(TextDocument document, DocumentLine line)
        {
            if (line.PreviousLine is not { } previous)
            {
                return;
            }

            string before = document.GetText(previous);
            string margin = before[..(before.Length - before.TrimStart().Length)];
            ISegment old = TextUtilities.GetLeadingWhitespace(document, line);
            document.Replace(old, before.TrimEnd().EndsWith(':') ? margin + "    " : margin);
        }

        public void IndentLines(TextDocument document, int beginLine, int endLine)
        {
        }
    }

    private sealed partial class CodeColors(FrameworkElement owner) : DocumentColorizingTransformer
    {
        public int WrongLine { get; set; }

        protected override void ColorizeLine(DocumentLine line)
        {
            string text = CurrentContext.Document.GetText(line);
            foreach (Match match in Parts().Matches(text))
            {
                string brush = match.Groups["note"].Success ? "AnWaSoft.Brush.TextMuted"
                    : match.Groups["text"].Success ? "AnWaSoft.Brush.Status.Ok"
                    : match.Groups["number"].Success ? "AnWaSoft.Brush.Status.Warning"
                    : match.Groups["word"].Success ? "AnWaSoft.Brush.Primary"
                    : "AnWaSoft.Brush.Accent";
                Color(line.Offset + match.Index, line.Offset + match.Index + match.Length, e => e.TextRunProperties.SetForegroundBrush(Find(brush)));
            }

            if (line.LineNumber == WrongLine && line.Length > 0)
            {
                Color(line.Offset, line.EndOffset, e => e.TextRunProperties.SetBackgroundBrush(Find("AnWaSoft.Brush.Status.ErrorTint")));
            }
        }

        private void Color(int start, int end, Action<VisualLineElement> change) => ChangeLinePart(start, end, change);

        private Brush Find(string name) => owner.TryFindResource(name) as Brush ?? Brushes.Gray;

        [GeneratedRegex("""(?<note>\#.*)|(?<text>"(\\.|[^"\\])*"?|'(\\.|[^'\\])*'?)|(?<word>\b(def|if|elif|else|and|or|not|pass|with|True|False|None)\b|\.\.\.)|(?<number>\b\d+(\.\d+)?\b)|@?\b\w+(?=\()""", RegexOptions.ExplicitCapture)]
        private static partial Regex Parts();
    }
}
