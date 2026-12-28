using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

using AnWaImapArchiver.Core.Rules;

using MaterialDesignThemes.Wpf;

using Path = System.Windows.Shapes.Path;

namespace AnWaImapArchiver.Controls;

/// <summary>A block of the graph. Screen readers see it as a button that selects it.</summary>
internal sealed class RuleBlock : ContentControl
{
    public const double MinBlockWidth = 150;
    public const double MaxBlockSize = 900;

    /// <summary>Null for the source block.</summary>
    public required RuleNode? Node { get; init; }

    /// <summary>A step has room for its two outputs; a condition needs less.</summary>
    public double SmallestHeight => Node is RuleCondition ? 64 : 88;

    public double SmallestWidth => Node is RuleGroup ? 110 : MinBlockWidth;

    public required Action Select { get; init; }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(RuleBlock owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

        public void Invoke() => owner.Select();

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(RuleBlock);
    }
}

/// <summary>
/// A rule as connected blocks: the way of the mail, and the conditions with their results. Blocks are added from the palette, moved with the mouse or the arrow keys and connected
/// by dragging from an output to a block, or with the fields next to the graph. A selected line or port is the place for
/// the next block.
/// </summary>
public sealed class RuleGraphView : UserControl
{
    private const double MinZoom = 0.3;
    private const double MaxZoom = 2.5;
    private const double PortSize = 16;

    /// <summary>Lines meet a block at the same height, however tall it is.</summary>
    private const double PortHeight = 44;

    private readonly Canvas _canvas = new() { Background = Brushes.Transparent, AllowDrop = true, Focusable = true, FocusVisualStyle = null };
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _details = new() { Margin = new Thickness(16, 0, 8, 0) };
    private const string CheckPrefix = "Check:";
    private readonly WrapPanel _palette = new();
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0) };
    private readonly Slider _zoomSlider = new() { Minimum = MinZoom, Maximum = MaxZoom, Value = 1, Width = 110, VerticalAlignment = VerticalAlignment.Center, Focusable = true, SmallChange = 0.1, LargeChange = 0.25, ToolTip = "Zoom, auch mit dem Mausrad" };
    private readonly TextBlock _zoomText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Center };
    private readonly DockPanel _wayBar = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _wayText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<UIElement> _lines = [];
    private readonly Dictionary<RuleBlock, List<FrameworkElement>> _ports = [];
    private Rule? _rule;
    private RuleEditor? _editor;
    private Action? _changed;
    private Action? _moved;

    /// <summary>The selected blocks; null is the source.</summary>
    private readonly List<RuleNode?> _blocks = [];

    /// <summary>The selected line or port. Blocks and an anchor are never selected together.</summary>
    private RuleAnchor? _anchor;

    /// <summary>The results of a mail from the dry run.</summary>
    private Dictionary<string, bool?>? _mailWay;

    /// <summary>The results that are shown: of a mail, or of trying out.</summary>
    private Dictionary<string, bool?>? _way;

    /// <summary>What the user has chosen for the tests while trying out; the others are "no".</summary>
    private readonly Dictionary<string, bool> _tried = [];
    private bool _isTrying = true;

    private RuleNode? _selected => _blocks is [var only] ? only : null;

    private bool _hasSelection => _blocks.Count == 1;

    /// <summary>True when the graph is to have all the room.</summary>
    public bool IsExpanded { get; private set; }

    public event EventHandler? ExpandedChanged;

    public RuleGraphView()
    {
        Focusable = false;
        _canvas.LayoutTransform = _zoom;
        _canvas.HorizontalAlignment = HorizontalAlignment.Left;
        _canvas.VerticalAlignment = VerticalAlignment.Top;
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _canvas };
        _scroll.PreviewMouseWheel += OnWheel;
        _scroll.SizeChanged += (_, _) => FillView();
        LetSelectArea();
        LetPan();
        _canvas.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(typeof(string)) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        _canvas.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(string)) is string name)
            {
                Add(name, e.GetPosition(_canvas), (e.OriginalSource as FrameworkElement)?.Tag as RuleAnchor);
            }
        };

        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = _scroll, ClipToBounds = true };
        frame.SetResourceReference(Border.BorderBrushProperty, "MaterialDesign.Brush.Separator.Background");
        frame.SetResourceReference(Border.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
        var details = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _details };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(350), MinWidth = 200 } } };
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.Transparent, Focusable = false, ToolTip = "Ziehen ändert die Breite der Fläche" };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(details, 2);
        grid.Children.Add(frame);
        grid.Children.Add(splitter);
        grid.Children.Add(details);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        tools.Children.Add(Tool(PackIconKind.MagnifyMinusOutline, "Verkleinern (Mausrad)", () => Zoom(_zoom.ScaleX - 0.1)));
        AutomationProperties.SetName(_zoomSlider, "Zoom");
        _zoomSlider.ValueChanged += (_, e) =>
        {
            if (Math.Abs(e.NewValue - _zoom.ScaleX) > 0.001)
            {
                Zoom(e.NewValue);
            }
        };
        tools.Children.Add(_zoomSlider);
        tools.Children.Add(Tool(PackIconKind.MagnifyPlusOutline, "Vergrößern (Mausrad)", () => Zoom(_zoom.ScaleX + 0.1)));
        tools.Children.Add(_zoomText);
        tools.Children.Add(Tool(PackIconKind.FitToPageOutline, "Alles zeigen", () => Fit(MinZoom)));
        tools.Children.Add(Tool(PackIconKind.AutoFix, "Bausteine ordnen", () =>
        {
            RuleGraph.Arrange(_rule!, all: true, SizeOf);
            Draw();
            _moved?.Invoke();
        }));
        tools.Children.Add(Switch(PackIconKind.SourceBranchCheck, "Ja und Nein ausprobieren", true, on =>
        {
            _isTrying = on;
            Draw();
            ShowDetails();
        }));
        tools.Children.Add(Switch(PackIconKind.ArrowExpandAll, "Große Fläche: Liste links ausblenden", false, on =>
        {
            IsExpanded = on;
            ExpandedChanged?.Invoke(this, EventArgs.Empty);
        }));
        DockPanel.SetDock(tools, Dock.Right);
        DockPanel.SetDock(_palette, Dock.Top);
        _hint.SetResourceReference(StyleProperty, "AnWaSoft.Text.Muted");
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { _palette, tools, _hint } };

        var close = Tool(PackIconKind.Close, "Weg ausblenden", () => ShowWay(null, string.Empty));
        DockPanel.SetDock(close, Dock.Right);
        _wayBar.Children.Add(close);
        _wayBar.Children.Add(_wayText);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_wayBar, Dock.Top);
        Content = new DockPanel { Children = { top, _wayBar, grid } };
        ShowZoom();
        PreviewKeyDown += OnKeyDown;
    }

    /// <summary>
    /// Shows a rule. <paramref name="changed"/> is called after a change of blocks and connections, and
    /// <paramref name="moved"/> when only the places are different.
    /// </summary>
    public void Show(Rule? rule, RuleEditor editor, Action changed, Action moved)
    {
        bool isOther = _rule?.Id != rule?.Id;
        (_rule, _editor, _changed, _moved) = (rule, editor, changed, moved);
        if (isOther)
        {
            (_anchor, _mailWay) = (null, null);
            _tried.Clear();
            _blocks.Clear();
            if (rule is not null)
            {
                _blocks.Add(null);
            }

            _wayBar.Visibility = Visibility.Collapsed;
            _scroll.ScrollToHome();
        }
        else if (rule is not null)
        {
            // Blocks and connections may be gone.
            RuleNode[] nodes = [.. RuleGraph.AllNodes(rule)];
            _blocks.RemoveAll(b => b is not null && !nodes.Contains(b));
            bool isThere = _anchor switch
            {
                LinkAnchor link => RuleGraph.GetLinks(rule).Contains(link.Link),
                ResultAnchor link => RuleGraph.GetConditionLinks(rule).Contains(link.Link),
                OutputAnchor output => (output.Block is null || nodes.Contains(output.Block)) && RuleGraph.PortsOf(output.Block).Contains(output.Port),
                InputAnchor input => nodes.Contains(input.Block),
                _ => false,
            };
            _anchor = isThere ? _anchor : null;
        }

        ShowPalette();
        Draw();
        ShowDetails();
        ShowHint(null);
        if (isOther)
        {
            // The size of the view is known after the layout. Very small blocks would not be readable.
            Dispatcher.BeginInvoke(() => Fit(0.85), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>Marks the way of a mail through the rule, or removes the marks.</summary>
    public void ShowWay(RuleDecision? decision, string text)
    {
        _mailWay = decision?.Results.Concat(decision.Visits.Select(v => KeyValuePair.Create(v.StepId, v.Result))).DistinctBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value);
        _wayText.Text = text;
        _wayBar.Visibility = decision is null ? Visibility.Collapsed : Visibility.Visible;
        Draw();
        if (decision is not null)
        {
            // After the fitting that follows the change of the rule.
            Dispatcher.BeginInvoke(() => Fit(MinZoom), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    #region Blocks

    private void ShowPalette()
    {
        _palette.Children.Clear();
        if (_rule is null)
        {
            return;
        }

        IEnumerable<string> names = RuleAction.KindsFor(_rule.Scope.Place).Select(k => k.ToString());
        foreach (string name in new[] { nameof(RuleBranch), nameof(RuleCheck) }.Concat(Enum.GetNames<RuleGroupMode>()).Concat(names))
        {
            string title = name switch
            {
                nameof(RuleBranch) => "Wenn",
                nameof(RuleCheck) => "Bedingung",
                _ => Enum.TryParse(name, out RuleGroupMode mode) ? RuleText.BlockName(mode) : RuleText.Name(Enum.Parse<RuleActionKind>(name)),
            };
            Button button = RuleEditor.Command("+ " + title, () => { });
            button.Click += (_, _) =>
            {
                if (name == nameof(RuleCheck))
                {
                    RuleEditor.ChooseProperty(button, property => Add(CheckPrefix + property, null, null));
                }
                else
                {
                    Add(name, null, null);
                }
            };
            button.Tag = name;
            button.ToolTip = "Anklicken fügt den Baustein an der ausgewählten Stelle ein. Er lässt sich auch in die Fläche oder auf eine Linie ziehen.";
            button.MouseEnter += (_, _) => ShowHint(name);
            button.MouseLeave += (_, _) => ShowHint(null);
            button.GotKeyboardFocus += (_, _) => ShowHint(name);
            button.LostKeyboardFocus += (_, _) => ShowHint(null);
            Point start = default;
            button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(this);
            button.PreviewMouseMove += (_, e) =>
            {
                Vector way = e.GetPosition(this) - start;
                if (e.LeftButton == MouseButtonState.Pressed && (Math.Abs(way.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(way.Y) > SystemParameters.MinimumVerticalDragDistance))
                {
                    DragDrop.DoDragDrop(button, name, DragDropEffects.Copy);
                }
            };
            _palette.Children.Add(button);
        }
    }

    /// <summary>A new block; <see cref="CheckPrefix"/> with a property stands for a condition that tests it.</summary>
    private static RuleNode? Create(string name) => name switch
    {
        nameof(RuleBranch) => new RuleBranch(),
        nameof(RuleCheck) => RuleCheck.For(RuleProperty.Subject),
        _ when name.StartsWith(CheckPrefix, StringComparison.Ordinal) => RuleCheck.For(Enum.Parse<RuleProperty>(name[CheckPrefix.Length..])),
        _ => Enum.TryParse(name, out RuleGroupMode mode) ? new RuleGroup { Mode = mode } : Enum.TryParse(name, out RuleActionKind kind) ? new RuleAction { Kind = kind } : null,
    };

    /// <summary>The place for a new block: the selected line, port or block. The first step goes to the source.</summary>
    private RuleAnchor? AnchorFor(RuleNode node) => _anchor
        ?? (_hasSelection ? new BlockAnchor(_selected) : node is RuleStep && _rule is { Steps.Count: 0 } ? new BlockAnchor(null) : null);

    /// <summary>Adds a block at the selected place, or with <paramref name="place"/> where it was dropped.</summary>
    private void Add(string name, Point? place, RuleAnchor? dropped)
    {
        if (_rule is not { } rule || Create(name) is not { } node)
        {
            return;
        }

        if (node is RuleCondition condition)
        {
            RuleGraph.Add(rule, condition);
        }
        else
        {
            RuleGraph.Add(rule, (RuleStep)node);
        }

        if (RuleGraph.PlanInsertion(rule, place is null ? AnchorFor(node) : dropped, node) is { } plan)
        {
            plan.Connect();
        }
        else if (place is { } point)
        {
            BlockSize size = RuleGraph.SizeFor(node);
            (node.X, node.Y) = (Math.Max(0, point.X - (size.Width / 2)), Math.Max(0, point.Y - (size.Height / 2)));
        }

        // The keyboard goes to the graph, so that Del and the arrows work for the new block.
        _canvas.Focus();
        Select(node, true, draw: false);
        _changed?.Invoke();
    }

    /// <summary>Says where the next block goes. Buttons whose block does not fit there are paler.</summary>
    private void ShowHint(string? name)
    {
        if (_rule is not { } rule)
        {
            _hint.Text = string.Empty;
            return;
        }

        foreach (Button button in _palette.Children.OfType<Button>())
        {
            button.Opacity = Create((string)button.Tag) is { } sample && RuleGraph.PlanInsertion(rule, AnchorFor(sample), sample) is not null ? 1 : 0.5;
        }

        if (name is not null && Create(name) is { } node)
        {
            string title = RuleGraph.NameOf(node is RuleCheck ? null : node);
            title = node is RuleCheck ? "„Bedingung“" : title;
            _hint.Text = RuleGraph.PlanInsertion(rule, AnchorFor(node), node) is { } plan ? $"{title} kommt {plan.Where}."
                : AnchorFor(node) is null ? $"{title} wird nicht verbunden, weil keine Stelle ausgewählt ist."
                : $"{title} passt an die ausgewählte Stelle nicht und wird nicht verbunden.";
            return;
        }

        _hint.Text = _anchor switch
        {
            LinkAnchor { Link: var l } => $"Verbindung von {RuleGraph.NameOf(l.From)} zu {RuleGraph.NameOf(l.To)}: Ein neuer Baustein kommt dazwischen, Entf löscht sie.",
            ResultAnchor { Link: var l } => $"Verbindung von {RuleGraph.NameOf(l.From)} zu {RuleGraph.NameOf(l.To)}: „UND“, „ODER“ oder „NICHT“ kommt dazwischen, Entf löscht sie.",
            OutputAnchor output => $"Ausgang von {RuleGraph.NameOf(output.Block)}: Ein neuer Baustein wird hier angeschlossen.",
            InputAnchor input => $"Eingang von {RuleGraph.NameOf(input.Block)}: Ein neuer Baustein wird hier angeschlossen.",
            _ => _blocks.Count switch
            {
                0 => "Wähle eine Linie, einen Anschluss oder einen Baustein aus, um dort einzufügen.",
                1 => $"{RuleGraph.NameOf(_selected)} ist ausgewählt. Zeige auf einen Knopf, um zu sehen, wohin der neue Baustein kommt.",
                var count => $"{count} Bausteine ausgewählt: Ziehen verschiebt sie gemeinsam, Entf löscht sie.",
            },
        };
    }

    /// <summary>Deletes the selected line or the selected blocks; the source stays.</summary>
    private bool RemoveSelection()
    {
        switch (_anchor)
        {
            case LinkAnchor link:
                RuleGraph.Detach(_rule!, link.Link.To);
                break;
            case ResultAnchor link:
                RuleGraph.Disconnect(_rule!, link.Link.From, link.Link.To);
                break;
            case null when _blocks.Any(b => b is not null):
                RuleGraph.RemoveAll(_rule!, _blocks.OfType<RuleNode>());
                break;
            default:
                return false;
        }

        Select(null, false, draw: false);
        _changed?.Invoke();
        return true;
    }

    private void Connect(RuleStep? from, RulePort port, RuleStep? to)
    {
        if (to is null)
        {
            if (RuleGraph.GetLinks(_rule!).FirstOrDefault(l => l.From == from && l.Port == port) is not { } link)
            {
                return;
            }

            RuleGraph.Detach(_rule!, link.To);
        }
        else if (RuleGraph.WhyNot(_rule!, from, port, to) is null)
        {
            RuleGraph.Connect(_rule!, from, port, to);
        }
        else
        {
            return;
        }

        _changed?.Invoke();
    }

    /// <summary>Connects the result of a condition. Dropped on an empty place it is taken off, when it is clear from where.</summary>
    private void Connect(RuleCondition from, RuleNode? to)
    {
        if (to is not null)
        {
            if (RuleGraph.WhyNot(_rule!, from, to) is not null)
            {
                return;
            }

            RuleGraph.Connect(_rule!, from, to);
        }
        else if (RuleGraph.TargetsOf(_rule!, from) is [var only])
        {
            RuleGraph.Disconnect(_rule!, from, only);
        }
        else
        {
            return;
        }

        _changed?.Invoke();
    }

    private void Select(RuleNode? node, bool selected, bool draw = true)
    {
        _anchor = null;
        _blocks.Clear();
        if (selected)
        {
            _blocks.Add(node);
        }

        if (draw)
        {
            ShowSelection();
        }
    }

    /// <summary>Selects a line or a port as the place for the next block.</summary>
    private void Select(RuleAnchor anchor)
    {
        _blocks.Clear();
        _anchor = anchor;
        _canvas.Focus();
        ShowSelection();
    }

    private void SelectBlocks(IEnumerable<RuleNode?> nodes)
    {
        RuleNode?[] chosen = [.. nodes.Distinct()];
        _anchor = null;
        _blocks.Clear();
        _blocks.AddRange(chosen);
        ShowSelection();
    }

    private void ShowSelection()
    {
        foreach (RuleBlock block in _ports.Keys)
        {
            Frame(block);
        }

        if (_ports.Count > 0)
        {
            DrawLines();
        }

        ShowDetails();
        ShowHint(null);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        // Fields and lists keep their keys.
        if (_rule is null || e.OriginalSource is TextBoxBase or ComboBox or ComboBoxItem or Slider)
        {
            return;
        }

        if (e.Key == Key.Delete)
        {
            e.Handled = RemoveSelection();
            return;
        }

        var block = e.OriginalSource as RuleBlock;
        if (block is null && e.OriginalSource != _canvas)
        {
            return;
        }

        (double x, double y) = e.Key switch { Key.Left => (-10, 0), Key.Right => (10, 0), Key.Up => (0, -10), Key.Down => (0, 10), _ => (0.0, 0.0) };
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SelectBlocks(_ports.Keys.Select(b => b.Node));
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && (_blocks.Count > 0 || _anchor is not null))
        {
            Select(null, false);
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space && block is not null)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                Toggle(block.Node);
            }
            else
            {
                block.Select();
            }

            e.Handled = true;
        }
        else if ((x, y) != (0, 0))
        {
            if (Keyboard.Modifiers == ModifierKeys.Shift && block is not null)
            {
                Resize(block, block.Width + x, block.Height + y);
                EndResize(block.Node);
            }
            else
            {
                Move(block is null || _blocks.Contains(block.Node) ? PlacesOf(_blocks) : PlacesOf([block.Node]), new Vector(x, y));
                _moved?.Invoke();
            }

            e.Handled = true;
        }
    }

    private void Toggle(RuleNode? node) => SelectBlocks(_blocks.Contains(node) ? _blocks.Where(b => b != node) : _blocks.Append(node));

    /// <summary>Dragging over an empty place selects the blocks in the frame; with Ctrl they are added.</summary>
    private void LetSelectArea()
    {
        Point? start = null;
        Rectangle? band = null;
        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource != _canvas)
            {
                return;
            }

            _canvas.Focus();
            start = e.GetPosition(_canvas);
            band = new Rectangle { StrokeThickness = 1.5, StrokeDashArray = [4, 2], IsHitTestVisible = false };
            band.SetResourceReference(Shape.StrokeProperty, "AnWaSoft.Brush.Accent");
            Panel.SetZIndex(band, 3);
            _canvas.Children.Add(band);
            _canvas.CaptureMouse();
            e.Handled = true;
        };
        _canvas.MouseMove += (_, e) =>
        {
            if (start is { } from && band is not null)
            {
                var area = new Rect(from, e.GetPosition(_canvas));
                Canvas.SetLeft(band, area.X);
                Canvas.SetTop(band, area.Y);
                (band.Width, band.Height) = (area.Width, area.Height);
            }
        };
        _canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (start is not { } from || !_canvas.IsMouseCaptured)
            {
                return;
            }

            var area = new Rect(from, e.GetPosition(_canvas));
            _canvas.ReleaseMouseCapture();
            IEnumerable<RuleNode?> before = Keyboard.Modifiers == ModifierKeys.Control ? _blocks : [];
            SelectBlocks(area.Width + area.Height < 6 ? before : before.Concat(_ports.Keys.Where(b => area.IntersectsWith(new Rect(Canvas.GetLeft(b), Canvas.GetTop(b), b.Width, b.Height))).Select(b => b.Node)));
        };
        _canvas.LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource == _canvas)
            {
                _canvas.Children.Remove(band);
                (start, band) = (null, null);
            }
        };
    }

    /// <summary>The right or the middle mouse button moves the visible part.</summary>
    private void LetPan()
    {
        Point? start = null;
        double x = 0, y = 0;
        _scroll.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
            {
                (start, x, y) = (e.GetPosition(_scroll), _scroll.HorizontalOffset, _scroll.VerticalOffset);
                _scroll.CaptureMouse();
                _scroll.Cursor = Cursors.ScrollAll;
                e.Handled = true;
            }
        };
        _scroll.PreviewMouseMove += (_, e) =>
        {
            if (start is { } from)
            {
                Vector way = e.GetPosition(_scroll) - from;
                _scroll.ScrollToHorizontalOffset(x - way.X);
                _scroll.ScrollToVerticalOffset(y - way.Y);
            }
        };
        _scroll.PreviewMouseUp += (_, e) =>
        {
            if (start is not null && e.ChangedButton is MouseButton.Right or MouseButton.Middle)
            {
                _scroll.ReleaseMouseCapture();
            }
        };
        _scroll.LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource == _scroll)
            {
                start = null;
                _scroll.Cursor = null;
            }
        };
    }

    #endregion

    #region Drawing

    private void Draw()
    {
        bool hadFocus = _canvas.IsKeyboardFocusWithin;
        _canvas.Children.Clear();
        _lines.Clear();
        _ports.Clear();
        if (_rule is not { } rule)
        {
            return;
        }

        // The size of a block follows from its text, and the places depend on the sizes.
        RuleGraph.Normalize(rule);
        _way = _mailWay ?? (_isTrying ? TryOut(rule) : null);
        AddBlock(null);
        foreach (RuleNode node in RuleGraph.AllNodes(rule))
        {
            AddBlock(node);
        }

        RuleGraph.Arrange(rule, all: false, SizeOf);
        foreach (RuleBlock block in _ports.Keys)
        {
            Place(block, block.Node?.X ?? rule.X!.Value, block.Node?.Y ?? rule.Y!.Value);
        }

        DrawLines();
        if (hadFocus)
        {
            // The keyboard stays in the graph, so that Del works for what is selected next.
            (_ports.Keys.FirstOrDefault(b => _hasSelection && b.Node == _selected) ?? (UIElement)_canvas).Focus();
        }
    }

    /// <summary>The results of all conditions with what the user has chosen for the tests, and the way that follows.</summary>
    private Dictionary<string, bool?> TryOut(Rule rule)
    {
        RuleWalk walk = RuleEvaluator.Try(rule, c => _tried.GetValueOrDefault(c.Id));
        var way = new Dictionary<string, bool?>(walk.Results);
        foreach (RuleVisit visit in walk.Visits)
        {
            way[visit.StepId] = visit.Result;
        }

        return way;
    }

    private bool IsTrying => _mailWay is null && _way is not null;

    private BlockSize SizeOf(RuleNode? node) => _ports.Keys.FirstOrDefault(b => b.Node == node) is { } block ? new BlockSize(block.Width, block.Height) : RuleGraph.SizeFor(node);

    private void AddBlock(RuleNode? node)
    {
        (string title, string text, string brush) = node switch
        {
            null => ("QUELLE", DescribeScope(_rule!.Scope), "AnWaSoft.Brush.Primary"),
            RuleBranch branch => ("WENN", RuleText.Describe(branch.Condition), "AnWaSoft.Brush.Accent"),
            RuleGroup group => ("LOGIK", RuleText.BlockName(group.Mode), RuleEditor.BrushOf(group.Mode)),
            RuleCheck check => ("BEDINGUNG", RuleText.Describe(check), "AnWaSoft.Brush.Status.Neutral"),
            RuleAction action => ("AKTION", RuleText.Describe(action, _editor!.AccountName), "AnWaSoft.Brush.Status.Ok"),
            _ => throw new InvalidOperationException("Unknown block."),
        };
        var label = new TextBlock { Text = title };
        label.SetResourceReference(StyleProperty, "AnWaSoft.Text.SectionLabel");
        var body = new TextBlock { Text = node is RuleBranch ? "Bedingung erfüllt?" : text, TextWrapping = TextWrapping.Wrap, FontWeight = node is RuleGroup ? FontWeights.Bold : FontWeights.Normal };
        var stripe = new Border { Height = 4, CornerRadius = new CornerRadius(6, 6, 0, 0) };
        stripe.SetResourceReference(Border.BackgroundProperty, brush);
        DockPanel.SetDock(stripe, Dock.Top);
        DockPanel.SetDock(label, Dock.Top);
        label.Margin = new Thickness(12, 5, 12, 1);
        body.Margin = new Thickness(12, 0, 12, 8);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = body };
        var border = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(1), CornerRadius = new CornerRadius(8), Child = new DockPanel { Children = { stripe, label, scroll } } };
        border.SetResourceReference(Border.BackgroundProperty, "MaterialDesign.Brush.Card.Background");
        RuleBlock block = null!;
        block = new RuleBlock { Node = node, Select = () => Select(node, true), Content = new Grid { Children = { border } }, Cursor = Cursors.SizeAll, ToolTip = node is RuleGroup joined ? $"{RuleText.Name(joined.Mode)}: {RuleText.Describe(joined)}" : text, Focusable = true, FocusVisualStyle = null };
        block.Width = Limit(node is null ? _rule!.Width : node.Width, RuleGraph.SizeFor(node).Width, block.SmallestWidth);
        block.MinHeight = block.SmallestHeight;
        block.SetResourceReference(ForegroundProperty, "MaterialDesign.Brush.Foreground");
        block.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        block.VerticalContentAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetName(block, $"{title}: {text}");
        block.GotKeyboardFocus += (_, _) => Frame(block);
        block.LostKeyboardFocus += (_, _) => Frame(block);
        Panel.SetZIndex(block, 1);
        _canvas.Children.Add(block);
        ((Grid)block.Content).Children.Add(CreateGrip(block));
        if (node is RuleCondition or RuleBranch && _way?.TryGetValue(node.Id, out bool? result) == true)
        {
            ((Grid)block.Content).Children.Add(CreateBadge(block, result));
        }

        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        block.Height = Limit(node is null ? _rule!.Height : node.Height, Math.Ceiling(block.DesiredSize.Height), block.SmallestHeight);

        var ports = new List<FrameworkElement>();
        foreach (RulePort port in RuleGraph.PortsOf(node))
        {
            ports.Add(AddPort(block, port));
        }

        _ports.Add(block, ports);
        Frame(block);
        LetMove(block);
    }

    private static double Limit(double? chosen, double automatic, double smallest) => chosen is { } size ? Math.Clamp(size, smallest, RuleBlock.MaxBlockSize) : automatic;

    /// <summary>The result in the corner of a block. While trying out, a click on that of a test changes it.</summary>
    private Border CreateBadge(RuleBlock block, bool? result)
    {
        string text = result switch { true => "ja", false => "nein", _ => "?" };
        string brush = result switch { true => "AnWaSoft.Brush.Status.Ok", false => "AnWaSoft.Brush.Status.Error", _ => "AnWaSoft.Brush.Status.Warning" };
        var word = new TextBlock { Text = text, FontWeight = FontWeights.Bold };
        word.SetResourceReference(TextBlock.ForegroundProperty, brush);
        var badge = new Border { Child = word, Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(0, 7, 8, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetHelpText(block, $"Ergebnis: {text}");
        if (IsTrying && block.Node is RuleCheck check)
        {
            badge.SetResourceReference(Border.BorderBrushProperty, brush);
            badge.Background = Brushes.Transparent;
            badge.Cursor = Cursors.Hand;
            badge.ToolTip = "Zum Ausprobieren zwischen „ja“ und „nein“ umschalten";
            badge.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                Switch(check);
            };
        }

        return badge;
    }

    private void Switch(RuleCheck check)
    {
        _tried[check.Id] = !_tried.GetValueOrDefault(check.Id);
        Draw();
        ShowDetails();
    }

    /// <summary>The corner that changes the size of a block; a double click goes back to the size of the text.</summary>
    private Border CreateGrip(RuleBlock block)
    {
        var lines = new Path { Data = Geometry.Parse("M 11,3 L 3,11 M 11,7 L 7,11"), StrokeThickness = 1.5, IsHitTestVisible = false };
        lines.SetResourceReference(Shape.StrokeProperty, "AnWaSoft.Brush.TextMuted");
        var grip = new Border { Width = 16, Height = 16, Background = Brushes.Transparent, Child = lines, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE, ToolTip = "Ziehen ändert die Größe, ein Doppelklick passt sie dem Text an" };
        Vector? rest = null;
        bool isChanged = false;
        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            block.Focus();
            Select(block.Node, true);
            if (e.ClickCount == 2)
            {
                ResetSize(block.Node);
                return;
            }

            // The pointer keeps its distance to the corner.
            Point point = e.GetPosition(block);
            rest = new Vector(block.Width - point.X, block.Height - point.Y);
            isChanged = false;
            grip.CaptureMouse();
        };
        grip.MouseMove += (_, e) =>
        {
            Point point = e.GetPosition(block);
            if (rest is { } distance && (isChanged || Math.Abs(point.X + distance.X - block.Width) + Math.Abs(point.Y + distance.Y - block.Height) > 3))
            {
                isChanged = true;
                Resize(block, point.X + distance.X, point.Y + distance.Y);
                e.Handled = true;
            }
        };
        grip.MouseLeftButtonUp += (_, e) =>
        {
            grip.ReleaseMouseCapture();
            e.Handled = true;
        };
        grip.LostMouseCapture += (_, e) =>
        {
            rest = null;
            e.Handled = true;
            if (isChanged)
            {
                isChanged = false;
                EndResize(block.Node);
            }
        };
        return grip;
    }

    private void Resize(RuleBlock block, double width, double height)
    {
        block.Width = Math.Clamp(Math.Round(width), block.SmallestWidth, RuleBlock.MaxBlockSize);
        block.Height = Math.Clamp(Math.Round(height), block.SmallestHeight, RuleBlock.MaxBlockSize);
        SetSize(block.Node, block.Width, block.Height);
        Place(block, Canvas.GetLeft(block), Canvas.GetTop(block));
        DrawLines();
    }

    private void SetSize(RuleNode? node, double? width, double? height)
    {
        if (node is null)
        {
            (_rule!.Width, _rule.Height) = (width, height);
        }
        else
        {
            (node.Width, node.Height) = (width, height);
        }
    }

    private void ResetSize(RuleNode? node)
    {
        SetSize(node, null, null);
        EndResize(node);
    }

    /// <summary>Draws again, so that no block covers another one, and keeps the keyboard at the block.</summary>
    private void EndResize(RuleNode? node) => Dispatcher.BeginInvoke(() =>
    {
        Draw();
        ShowDetails();
        _ports.Keys.FirstOrDefault(b => b.Node == node)?.Focus();
        _moved?.Invoke();
    });

    private Grid AddPort(RuleBlock block, RulePort port)
    {
        var dot = new Ellipse { StrokeThickness = 2 };
        dot.SetResourceReference(Shape.FillProperty, "MaterialDesign.Brush.Card.Background");
        dot.SetResourceReference(Shape.StrokeProperty, port switch { RulePort.Yes => "AnWaSoft.Brush.Status.Ok", RulePort.No => "AnWaSoft.Brush.Status.Error", _ => "AnWaSoft.Brush.Primary" });
        var element = new Grid { Width = PortSize, Height = PortSize, Children = { dot }, Cursor = Cursors.Cross, Tag = port, Background = Brushes.Transparent, ToolTip = "Auf einen anderen Baustein ziehen, um ihn zu verbinden; ins Leere ziehen, um zu trennen. Anklicken wählt den Anschluss für den nächsten Baustein aus." };
        Panel.SetZIndex(element, 2);
        _canvas.Children.Add(element);
        Path? line = null;
        Point pressed = default;
        element.MouseLeftButtonDown += (_, e) =>
        {
            pressed = e.GetPosition(_canvas);
            line = CreateLine(OutputOf(block, port), e.GetPosition(_canvas), true);
            _canvas.Children.Add(line);
            element.CaptureMouse();
            e.Handled = true;
        };
        element.MouseMove += (_, e) =>
        {
            if (line is not null)
            {
                line.Data = Curve(OutputOf(block, port), e.GetPosition(_canvas));
            }
        };
        element.LostMouseCapture += (_, _) =>
        {
            _canvas.Children.Remove(line);
            line = null;
        };
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (line is null)
            {
                return;
            }

            Point point = e.GetPosition(_canvas);
            element.ReleaseMouseCapture();
            if ((point - pressed).Length < 4)
            {
                Select(new OutputAnchor(block.Node, port));
                return;
            }

            RuleBlock? target = _ports.Keys.LastOrDefault(b => new Rect(Canvas.GetLeft(b) - 12, Canvas.GetTop(b) - 12, b.Width + 24, b.Height + 24).Contains(point));
            if (block.Node is RuleCondition condition)
            {
                if (target is null || target.Node is not null)
                {
                    Connect(condition, target?.Node);
                }
            }
            else if (target is null || target.Node is RuleStep)
            {
                Connect((RuleStep?)block.Node, port, (RuleStep?)target?.Node);
            }
        };
        return element;
    }

    /// <summary>A block is dragged alone or with the other selected ones. Ctrl or Shift adds it to the selection.</summary>
    private void LetMove(RuleBlock block)
    {
        Point? start = null;
        bool hasMoved = false;
        List<(RuleBlock Block, Point Place)> places = [];
        block.MouseLeftButtonDown += (_, e) =>
        {
            block.Focus();
            e.Handled = true;
            if (Keyboard.Modifiers is ModifierKeys.Control or ModifierKeys.Shift)
            {
                Toggle(block.Node);
                return;
            }

            if (!_blocks.Contains(block.Node))
            {
                Select(block.Node, true);
            }

            (start, hasMoved, places) = (e.GetPosition(_canvas), false, PlacesOf(_blocks));
            block.CaptureMouse();
        };
        block.MouseMove += (_, e) =>
        {
            if (start is { } from && e.GetPosition(_canvas) - from is var way && (hasMoved || way.Length > 3))
            {
                hasMoved = true;
                Move(places, way);
            }
        };
        block.LostMouseCapture += (_, _) =>
        {
            start = null;
            if (hasMoved)
            {
                hasMoved = false;
                _moved?.Invoke();
            }
        };
        block.MouseLeftButtonUp += (_, _) =>
        {
            // A click on one of several selected blocks selects it alone.
            bool isClick = start is not null && !hasMoved && _blocks.Count > 1;
            block.ReleaseMouseCapture();
            if (isClick)
            {
                Select(block.Node, true);
            }
        };
    }

    private List<(RuleBlock Block, Point Place)> PlacesOf(IEnumerable<RuleNode?> nodes) =>
        [.. nodes.Select(n => _ports.Keys.First(b => b.Node == n)).Select(b => (b, new Point(Canvas.GetLeft(b), Canvas.GetTop(b))))];

    /// <summary>Moves blocks from their places; at the edge all of them stop, so that they keep their distances.</summary>
    private void Move(List<(RuleBlock Block, Point Place)> places, Vector way)
    {
        if (places.Count == 0)
        {
            return;
        }

        way = new Vector(Math.Max(way.X, -places.Min(p => p.Place.X)), Math.Max(way.Y, -places.Min(p => p.Place.Y)));
        foreach ((RuleBlock block, Point place) in places)
        {
            (double x, double y) = (Math.Round(place.X + way.X), Math.Round(place.Y + way.Y));
            if (block.Node is { } node)
            {
                (node.X, node.Y) = (x, y);
            }
            else
            {
                (_rule!.X, _rule.Y) = (x, y);
            }

            Place(block, x, y);
        }

        DrawLines();
    }

    private void Place(RuleBlock block, double x, double y)
    {
        Canvas.SetLeft(block, x);
        Canvas.SetTop(block, y);
        foreach (FrameworkElement element in _ports[block])
        {
            Point output = OutputOf(block, (RulePort)element.Tag);
            Canvas.SetLeft(element, output.X - (PortSize / 2));
            Canvas.SetTop(element, output.Y - (PortSize / 2));
        }
    }

    private void DrawLines()
    {
        _lines.ForEach(_canvas.Children.Remove);
        _lines.Clear();
        _canvas.Width = _ports.Keys.Max(b => Canvas.GetLeft(b) + b.Width) + 40;
        _canvas.Height = _ports.Keys.Max(b => Canvas.GetTop(b) + b.Height) + 40;
        foreach (RuleLink link in RuleGraph.GetLinks(_rule!))
        {
            RuleBlock from = _ports.Keys.First(b => b.Node == link.From), to = _ports.Keys.First(b => b.Node == link.To);
            bool isWay = _way is not null && _way.ContainsKey(link.To.Id);
            Path line = CreateLine(OutputOf(from, link.Port), new Point(Canvas.GetLeft(to), Canvas.GetTop(to) + PortHeight), isWay);
            line.Opacity = _way is null || isWay ? 1 : 0.45;
            AddLine(line, new LinkAnchor(link));
        }

        foreach (ConditionLink link in RuleGraph.GetConditionLinks(_rule!))
        {
            RuleBlock from = _ports.Keys.First(b => b.Node == link.From), to = _ports.Keys.First(b => b.Node == link.To);
            bool? result = null;
            bool isKnown = _way?.TryGetValue(link.From.Id, out result) == true && (IsTrying || _way.ContainsKey(link.To.Id));
            Path line = CreateLine(OutputOf(from, RulePort.Result), InputOf(to), isKnown, to.Node is RuleBranch);
            line.StrokeDashArray = [3, 2];
            if (isKnown)
            {
                line.StrokeThickness = 2.5;
                line.SetResourceReference(Shape.StrokeProperty, result switch { true => "AnWaSoft.Brush.Status.Ok", false => "AnWaSoft.Brush.Status.Error", _ => "AnWaSoft.Brush.Status.Warning" });
            }

            AddLine(line, new ResultAnchor(link));
        }

        // The inputs, where a new block can be connected.
        foreach (RuleBlock block in _ports.Keys)
        {
            if (block.Node is RuleStep step)
            {
                AddInput(new Point(Canvas.GetLeft(block), Canvas.GetTop(block) + PortHeight), new InputAnchor(step, false));
            }

            if (block.Node is { } node && RuleGraph.InputsOf(node) is not null)
            {
                AddInput(InputOf(block), new InputAnchor(node, true));
            }
        }

        foreach (RuleBlock block in _ports.Keys.Where(b => b.Node is RuleBranch))
        {
            foreach (RulePort port in new[] { RulePort.Yes, RulePort.No })
            {
                Point output = OutputOf(block, port);
                var text = new TextBlock { Text = port == RulePort.Yes ? "ja" : "nein", FontWeight = FontWeights.Bold, IsHitTestVisible = false };
                text.SetResourceReference(TextBlock.ForegroundProperty, port == RulePort.Yes ? "AnWaSoft.Brush.Status.Ok" : "AnWaSoft.Brush.Status.Error");
                Canvas.SetLeft(text, output.X + 11);
                Canvas.SetTop(text, output.Y - 19);
                _lines.Add(text);
                _canvas.Children.Add(text);
            }
        }
    }

    /// <summary>Draws a connection and a wide invisible line above it, so that it is easy to hit.</summary>
    private void AddLine(Path line, RuleAnchor anchor)
    {
        if (anchor == _anchor)
        {
            line.StrokeThickness = 5;
            line.Opacity = 1;
            line.SetResourceReference(Shape.StrokeProperty, "AnWaSoft.Brush.Accent");
        }

        var area = new Path { Data = line.Data, Stroke = Brushes.Transparent, StrokeThickness = 16, Cursor = Cursors.Hand, Tag = anchor, AllowDrop = true, ToolTip = "Anklicken wählt die Verbindung aus: Neue Bausteine kommen dazwischen, Entf löscht sie" };
        LetSelect(area, anchor);
        _lines.Add(line);
        _lines.Add(area);
        _canvas.Children.Add(line);
        _canvas.Children.Add(area);
    }

    private void AddInput(Point place, InputAnchor anchor)
    {
        bool isSelected = anchor == _anchor;
        double size = isSelected ? 13 : 9;
        var mark = new Rectangle { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(45) };
        mark.SetResourceReference(Shape.FillProperty, isSelected ? "AnWaSoft.Brush.Accent" : "AnWaSoft.Brush.TextMuted");
        var element = new Grid { Width = PortSize + 4, Height = PortSize + 4, Background = Brushes.Transparent, Children = { mark }, Cursor = Cursors.Hand, Tag = anchor, ToolTip = "Anklicken wählt den Anschluss für den nächsten Baustein aus" };
        LetSelect(element, anchor);
        Canvas.SetLeft(element, place.X - (element.Width / 2));
        Canvas.SetTop(element, place.Y - (element.Height / 2));
        Panel.SetZIndex(element, 2);
        _lines.Add(element);
        _canvas.Children.Add(element);
    }

    private void LetSelect(UIElement element, RuleAnchor anchor) => element.MouseLeftButtonDown += (_, e) =>
    {
        e.Handled = true;
        Select(anchor);
    };

    private static Path CreateLine(Point from, Point to, bool strong, bool fromBelow = false)
    {
        var line = new Path { Data = Curve(from, to, fromBelow), StrokeThickness = strong ? 3.5 : 2, IsHitTestVisible = false };
        line.SetResourceReference(Shape.StrokeProperty, strong ? "AnWaSoft.Brush.Primary" : "AnWaSoft.Brush.TextMuted");
        return line;
    }

    private static PathGeometry Curve(Point from, Point to, bool fromBelow = false)
    {
        double bend = Math.Max(30, Math.Abs(to.X - from.X) / 2);
        Point end = fromBelow ? new Point(to.X, to.Y + Math.Max(30, Math.Abs(to.Y - from.Y) / 2)) : new Point(to.X - bend, to.Y);
        return new PathGeometry([new PathFigure(from, [new BezierSegment(new Point(from.X + bend, from.Y), end, to, true)], false)]);
    }

    private static Point OutputOf(RuleBlock block, RulePort port) => new(Canvas.GetLeft(block) + block.Width,
        Canvas.GetTop(block) + port switch { RulePort.Yes => 28, RulePort.No => 66, RulePort.Result => block.Height / 2, _ => PortHeight });

    /// <summary>Where a result reaches a block: "Wenn" from below, because the mail comes from the left.</summary>
    private static Point InputOf(RuleBlock block) => block.Node is RuleBranch
        ? new(Canvas.GetLeft(block) + (block.Width / 2), Canvas.GetTop(block) + block.Height)
        : new(Canvas.GetLeft(block), Canvas.GetTop(block) + (block.Height / 2));

    private void Frame(RuleBlock block)
    {
        if (!_ports.TryGetValue(block, out var ports))
        {
            // A block that was just replaced loses the keyboard after it is gone.
            return;
        }

        var border = (Border)((Grid)block.Content).Children[0];
        bool isSelected = _blocks.Contains(block.Node);
        bool isOnWay = _way is null || block.Node is null || _way.ContainsKey(block.Node.Id);
        bool isWay = _mailWay is not null && isOnWay;
        // Frame and padding always take the same room, so that a selected block needs no other size.
        double frame = isSelected || isWay || block.IsKeyboardFocused ? 2 : 1;
        border.BorderThickness = new Thickness(frame);
        border.Padding = new Thickness(2 - frame);
        border.SetResourceReference(Border.BorderBrushProperty, isSelected ? "AnWaSoft.Brush.Accent" : isWay || block.IsKeyboardFocused ? "AnWaSoft.Brush.Primary" : "MaterialDesign.Brush.Separator.Background");
        border.Opacity = isOnWay ? 1 : 0.5;
        foreach (FrameworkElement port in ports)
        {
            bool isAnchor = _anchor == new OutputAnchor(block.Node, (RulePort)port.Tag);
            ((Shape)((Grid)port).Children[0]).SetResourceReference(Shape.FillProperty, isAnchor ? "AnWaSoft.Brush.Accent" : "MaterialDesign.Brush.Card.Background");
        }
    }

    private string DescribeScope(RuleScope scope)
    {
        if (scope.Place == RulePlace.View)
        {
            return "Mails in der Liste";
        }

        string accounts = scope.Accounts.Count switch { 0 => "alle Konten", 1 => _editor!.AccountName(scope.Accounts[0]), var count => $"{count} Konten" };
        string folders = scope.Folders switch { RuleFolders.Inbox => "Posteingang", RuleFolders.All => "Alle eigenen Ordner", _ => scope.ChosenFolders.Count == 0 ? "Noch kein Ordner" : RuleText.Join(scope.ChosenFolders) };
        return $"{folders}{(scope.Place == RulePlace.Archive ? " im Archiv" : string.Empty)}, {accounts}";
    }

    #endregion

    #region Details

    private void ShowDetails()
    {
        _details.Children.Clear();
        if (_rule is not { } rule || _editor is not { } editor)
        {
            return;
        }

        if (_anchor is not null || _blocks.Count > 1)
        {
            (string title, string text, string? delete) = _anchor switch
            {
                LinkAnchor { Link: var l } => ("Verbindung", $"Weg der Mail von {RuleGraph.NameOf(l.From)} zu {RuleGraph.NameOf(l.To)}", "Verbindung löschen"),
                ResultAnchor { Link: var l } => ("Verbindung", $"Ergebnis von {RuleGraph.NameOf(l.From)} an {RuleGraph.NameOf(l.To)}", "Verbindung löschen"),
                OutputAnchor output => ("Anschluss", $"Ausgang von {RuleGraph.NameOf(output.Block)}", null),
                InputAnchor input => ("Anschluss", $"Eingang von {RuleGraph.NameOf(input.Block)}", null),
                _ => ("Auswahl", $"{_blocks.Count} Bausteine", _blocks.Any(b => b is not null) ? "Bausteine löschen" : null),
            };
            AddText(title, "AnWaSoft.Text.Value");
            AddText(text, "AnWaSoft.Text.Muted");
            if (delete is not null)
            {
                Button remove = RuleEditor.Command(delete, () => RemoveSelection());
                remove.HorizontalAlignment = HorizontalAlignment.Left;
                _details.Children.Add(remove);
            }

            return;
        }

        if (!_hasSelection)
        {
            AddText("Einen Baustein anklicken, um ihn zu bearbeiten. Zum Verbinden vom Punkt am rechten Rand auf den nächsten Baustein ziehen. Durchgezogene Linien sind der Weg der Mail, gestrichelte die Ergebnisse der Bedingungen.", "AnWaSoft.Text.Muted");
            AddText("Mehrere Bausteine: mit gedrückter Maustaste einen Rahmen ziehen oder mit Strg anklicken. Das Mausrad zoomt, die rechte Maustaste verschiebt den Ausschnitt.", "AnWaSoft.Text.Muted");
            AddText("Ausprobieren: Ein Klick auf „ja“ oder „nein“ an einer Bedingung schaltet sie um. Mails werden dabei nicht verändert.", "AnWaSoft.Text.Muted");
            return;
        }

        AddText(_selected switch { null => "Quelle", RuleBranch => "Wenn", RuleGroup => "Logik", RuleCheck => "Bedingung", _ => "Aktion" }, "AnWaSoft.Text.Value");
        switch (_selected)
        {
            case null:
                _details.Children.Add(editor.ForScope(rule.Scope));
                break;
            case RuleGroup group:
                _details.Children.Add(RuleEditor.Choose("Verknüpfung", 300, [.. Enum.GetValues<RuleGroupMode>().Select(m => new Choice<RuleGroupMode>(m, RuleText.Name(m)))], group.Mode, value =>
                {
                    group.Mode = value;
                    _changed?.Invoke();
                }));
                break;
            case RuleCheck check:
                _details.Children.Add(editor.ForCheck(check, null));
                if (IsTrying)
                {
                    Button turn = RuleEditor.Command($"Ausprobieren: auf „{(_tried.GetValueOrDefault(check.Id) ? "nein" : "ja")}“ stellen", () => Switch(check));
                    turn.HorizontalAlignment = HorizontalAlignment.Left;
                    _details.Children.Add(turn);
                }

                break;
            case RuleAction action:
                _details.Children.Add(editor.ForAction(action, rule.Scope.Place, null));
                break;
        }

        RuleCondition[] conditions = [.. RuleGraph.AllConditions(rule)];
        if (_selected is { } receiver && RuleGraph.InputsOf(receiver) is { } inputs)
        {
            ShowConnections(RuleGraph.HasOneInput(receiver) ? "Eingang" : "Eingänge", inputs, input => RuleGraph.Disconnect(rule, input, receiver),
                RuleGraph.HasOneInput(receiver) && inputs.Count > 0 ? "Durch andere Bedingung ersetzen" : "Bedingung anschließen", conditions.Where(c => RuleGraph.WhyNot(rule, c, receiver) is null), input => RuleGraph.Connect(rule, input, receiver));
        }

        if (_selected is RuleCondition sender)
        {
            ShowConnections("Ergebnis geht an", RuleGraph.TargetsOf(rule, sender), target => RuleGraph.Disconnect(rule, sender, target),
                "Ergebnis weitergeben an", RuleGraph.AllNodes(rule).Where(n => RuleGraph.WhyNot(rule, sender, n) is null), target => RuleGraph.Connect(rule, sender, target));
        }
        else
        {
            var from = (RuleStep?)_selected;
            IReadOnlyList<RuleLink> links = RuleGraph.GetLinks(rule);
            RuleStep[] steps = [.. RuleGraph.AllSteps(rule)];
            foreach (RulePort port in RuleGraph.PortsOf(from))
            {
                Choice<RuleStep?>[] choices = [new(null, "– nichts –"), .. steps.Where(s => RuleGraph.WhyNot(rule, from, port, s) is null).Select(s => new Choice<RuleStep?>(s, Describe(s)))];
                _details.Children.Add(RuleEditor.Choose(port switch { RulePort.Yes => "Bei „ja“ weiter mit", RulePort.No => "Bei „nein“ weiter mit", _ => "Weiter mit" }, 300, choices,
                    links.FirstOrDefault(l => l.From == from && l.Port == port)?.To, to => Connect(from, port, to)));
            }
        }

        if (_selected is null ? rule.Width is not null : _selected.Width is not null)
        {
            RuleNode? sized = _selected;
            Button automatic = RuleEditor.Command("Größe dem Text anpassen", () => ResetSize(sized));
            automatic.HorizontalAlignment = HorizontalAlignment.Left;
            _details.Children.Add(automatic);
        }

        if (_selected is not null)
        {
            Button delete = RuleEditor.Command("Baustein löschen", () => RemoveSelection());
            delete.HorizontalAlignment = HorizontalAlignment.Left;
            _details.Children.Add(delete);
        }

        string Describe(RuleNode node) => node switch
        {
            RuleBranch branch => "Wenn " + RuleText.Describe(branch.Condition),
            RuleGroup group => $"{RuleText.BlockName(group.Mode)}: {RuleText.Describe(group)}",
            RuleCheck check => RuleText.Describe(check),
            _ => RuleText.Describe((RuleAction)node, editor.AccountName),
        };

        // The connected blocks, each with a button to take it off, and a field for one more.
        void ShowConnections<T>(string title, IReadOnlyList<T> connected, Action<T> remove, string add, IEnumerable<T> possible, Action<T> connect) where T : RuleNode
        {
            AddText(title, "AnWaSoft.Text.Muted");
            foreach (T node in connected)
            {
                string text = Describe(node);
                Button cut = editor.Delete($"Verbindung trennen: {text}", () => remove(node));
                DockPanel.SetDock(cut, Dock.Right);
                _details.Children.Add(new DockPanel { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Children = { cut, new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text, VerticalAlignment = VerticalAlignment.Center } } });
            }

            Choice<T>[] choices = [.. possible.Select(n => new Choice<T>(n, Describe(n)))];
            if (choices.Length > 0)
            {
                _details.Children.Add(RuleEditor.Choose<T?>(add, 300, [.. choices.Select(c => new Choice<T?>(c.Value, c.Text))], null, node =>
                {
                    connect(node!);
                    _changed?.Invoke();
                }));
            }
        }

        void AddText(string text, string style)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            block.SetResourceReference(StyleProperty, style);
            _details.Children.Add(block);
        }
    }

    /// <summary>Shows changed texts in the blocks while the user types next to the graph.</summary>
    public void RefreshTexts()
    {
        Draw();
        ShowHint(null);
    }

    #endregion

    #region Zoom

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta);
        }
        else
        {
            Zoom(_zoom.ScaleX * (e.Delta > 0 ? 1.12 : 1 / 1.12), e.GetPosition(_scroll));
        }

        e.Handled = true;
    }

    /// <summary>Changes the zoom; what is at <paramref name="center"/> stays there, without it the middle.</summary>
    private void Zoom(double value, Point? center = null)
    {
        Point place = center ?? new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2);
        double x = (_scroll.HorizontalOffset + place.X) / _zoom.ScaleX, y = (_scroll.VerticalOffset + place.Y) / _zoom.ScaleY;
        _zoom.ScaleX = _zoom.ScaleY = Math.Clamp(Math.Round(value, 2), MinZoom, MaxZoom);
        FillView();
        ShowZoom();
        _scroll.UpdateLayout();
        _scroll.ScrollToHorizontalOffset((x * _zoom.ScaleX) - place.X);
        _scroll.ScrollToVerticalOffset((y * _zoom.ScaleY) - place.Y);
    }

    /// <summary>The canvas fills at least the visible part, so that a frame can be drawn everywhere.</summary>
    private void FillView() =>
        (_canvas.MinWidth, _canvas.MinHeight) = (Math.Max(0, _scroll.ActualWidth - 20) / _zoom.ScaleX, Math.Max(0, _scroll.ActualHeight - 20) / _zoom.ScaleY);

    private void Fit(double smallest)
    {
        if (_canvas is { Width: > 0, Height: > 0 } && _scroll.ActualWidth > 0)
        {
            Zoom(Math.Floor(Math.Max(smallest, Math.Min(1, Math.Min((_scroll.ActualWidth - 4) / _canvas.Width, (_scroll.ActualHeight - 4) / _canvas.Height))) * 100) / 100);
            _scroll.ScrollToHome();
        }
    }

    private void ShowZoom()
    {
        _zoomText.Text = $"{_zoom.ScaleX * 100:N0} %";
        _zoomSlider.Value = _zoom.ScaleX;
    }

    private static ToggleButton Switch(PackIconKind icon, string name, bool isOn, Action<bool> change)
    {
        var button = new ToggleButton { Content = new PackIcon { Kind = icon, Width = 20, Height = 20 }, Width = 34, Height = 34, ToolTip = name, IsChecked = isOn };
        button.SetResourceReference(StyleProperty, "MaterialDesignFlatToggleButton");
        AutomationProperties.SetName(button, name);
        button.Checked += (_, _) => change(true);
        button.Unchecked += (_, _) => change(false);
        return button;
    }

    private static Button Tool(PackIconKind icon, string name, Action click)
    {
        var button = new Button { Content = new PackIcon { Kind = icon, Width = 20, Height = 20 }, Width = 34, Height = 34, ToolTip = name };
        button.SetResourceReference(StyleProperty, "MaterialDesignIconButton");
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    #endregion
}
