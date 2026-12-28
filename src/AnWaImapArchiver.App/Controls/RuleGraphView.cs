using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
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
    public const double MinBlockHeight = 88;
    public const double MaxBlockSize = 900;

    /// <summary>Null for the source block.</summary>
    public required RuleStep? Step { get; init; }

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
/// A rule as connected blocks. Blocks are added from the palette, moved with the mouse or the arrow keys and connected
/// by dragging from an output to a block, or with the fields next to the graph.
/// </summary>
public sealed class RuleGraphView : UserControl
{
    private const double MinZoom = 0.4;
    private const double MaxZoom = 1.6;
    private const double PortSize = 16;

    /// <summary>Lines meet a block at the same height, however tall it is.</summary>
    private const double PortHeight = 44;

    private readonly Canvas _canvas = new() { Background = Brushes.Transparent, AllowDrop = true, Focusable = false };
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _details = new() { Margin = new Thickness(16, 0, 8, 0) };
    private readonly WrapPanel _palette = new();
    private readonly TextBlock _zoomText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Center };
    private readonly DockPanel _wayBar = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _wayText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<UIElement> _lines = [];
    private readonly Dictionary<RuleBlock, List<FrameworkElement>> _ports = [];
    private Rule? _rule;
    private RuleEditor? _editor;
    private Action? _changed;
    private Action? _moved;
    private RuleStep? _selected;
    private bool _hasSelection;
    private Dictionary<string, bool?>? _way;

    public RuleGraphView()
    {
        Focusable = false;
        _canvas.LayoutTransform = _zoom;
        _canvas.HorizontalAlignment = HorizontalAlignment.Left;
        _canvas.VerticalAlignment = VerticalAlignment.Top;
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _canvas };
        _scroll.PreviewMouseWheel += OnWheel;
        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (e.Source == _canvas)
            {
                Select(null, false);
            }
        };
        _canvas.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(typeof(string)) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        _canvas.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(string)) is string name)
            {
                Add(name, e.GetPosition(_canvas));
            }
        };

        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = _scroll, ClipToBounds = true };
        frame.SetResourceReference(Border.BorderBrushProperty, "MaterialDesign.Brush.Separator.Background");
        frame.SetResourceReference(Border.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
        var details = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _details };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(350) } } };
        Grid.SetColumn(details, 1);
        grid.Children.Add(frame);
        grid.Children.Add(details);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        tools.Children.Add(Tool(PackIconKind.MagnifyMinusOutline, "Verkleinern (Strg und Mausrad)", () => Zoom(_zoom.ScaleX - 0.1)));
        tools.Children.Add(_zoomText);
        tools.Children.Add(Tool(PackIconKind.MagnifyPlusOutline, "Vergrößern (Strg und Mausrad)", () => Zoom(_zoom.ScaleX + 0.1)));
        tools.Children.Add(Tool(PackIconKind.FitToPageOutline, "Alles zeigen", () => Fit(MinZoom)));
        tools.Children.Add(Tool(PackIconKind.AutoFix, "Bausteine ordnen", () =>
        {
            RuleGraph.Arrange(_rule!, all: true, SizeOf);
            Draw();
            _moved?.Invoke();
        }));
        DockPanel.SetDock(tools, Dock.Right);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { tools, _palette } };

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
            (_selected, _hasSelection, _way) = (null, rule is not null, null);
            _wayBar.Visibility = Visibility.Collapsed;
            _scroll.ScrollToHome();
        }
        else if (_selected is not null)
        {
            // The block may be gone.
            _selected = rule is null ? null : RuleGraph.AllSteps(rule).FirstOrDefault(s => s.Id == _selected.Id);
        }

        ShowPalette();
        Draw();
        ShowDetails();
        if (isOther)
        {
            // The size of the view is known after the layout. Very small blocks would not be readable.
            Dispatcher.BeginInvoke(() => Fit(0.7), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>Marks the way of a mail through the rule, or removes the marks.</summary>
    public void ShowWay(IReadOnlyList<RuleVisit>? visits, string text)
    {
        _way = visits?.ToDictionary(v => v.StepId, v => v.Result);
        _wayText.Text = text;
        _wayBar.Visibility = visits is null ? Visibility.Collapsed : Visibility.Visible;
        Draw();
        if (visits is not null)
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

        IEnumerable<string> names = Enum.GetValues<RuleActionKind>().Where(k => _rule.Scope.Place == RulePlace.Server || k is RuleActionKind.Move or RuleActionKind.Keep).Select(k => k.ToString());
        foreach (string name in names.Prepend(nameof(RuleBranch)))
        {
            Button button = RuleEditor.Command("+ " + (name == nameof(RuleBranch) ? "Wenn" : RuleText.Name(Enum.Parse<RuleActionKind>(name))), () => Add(name, null));
            button.ToolTip = "Anklicken fügt den Baustein nach dem ausgewählten ein. Er lässt sich auch in die Fläche ziehen.";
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

    private void Add(string name, Point? place)
    {
        if (_rule is not { } rule)
        {
            return;
        }

        RuleStep step = name == nameof(RuleBranch) ? RuleFormView.NewBranch() : Enum.TryParse(name, out RuleActionKind kind) ? new RuleAction { Kind = kind } : null!;
        if (step is null)
        {
            return;
        }

        RuleGraph.Add(rule, step);
        if (place is { } point)
        {
            (step.X, step.Y) = (Math.Max(0, point.X - (RuleGraph.DefaultSize.Width / 2)), Math.Max(0, point.Y - (RuleGraph.DefaultSize.Height / 2)));
        }
        else if (_hasSelection || rule.Steps.Count == 0)
        {
            RuleGraph.Insert(rule, _hasSelection ? _selected : null, step);
        }

        Select(step, true, draw: false);
        _changed?.Invoke();
    }

    private void Remove(RuleStep step)
    {
        RuleGraph.Remove(_rule!, step);
        Select(null, false, draw: false);
        _changed?.Invoke();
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

    private void Select(RuleStep? step, bool selected, bool draw = true)
    {
        (_selected, _hasSelection) = (step, selected);
        if (draw)
        {
            foreach (RuleBlock block in _ports.Keys)
            {
                Frame(block);
            }

            ShowDetails();
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not RuleBlock block || _rule is null)
        {
            return;
        }

        (double x, double y) = e.Key switch { Key.Left => (-10, 0), Key.Right => (10, 0), Key.Up => (0, -10), Key.Down => (0, 10), _ => (0.0, 0.0) };
        if (e.Key == Key.Delete && block.Step is { } step)
        {
            Remove(step);
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space)
        {
            block.Select();
            e.Handled = true;
        }
        else if ((x, y) != (0, 0))
        {
            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                Resize(block, block.Width + x, block.Height + y);
                EndResize(block.Step);
            }
            else
            {
                MoveTo(block, Canvas.GetLeft(block) + x, Canvas.GetTop(block) + y);
                _moved?.Invoke();
            }

            e.Handled = true;
        }
    }

    #endregion

    #region Drawing

    private void Draw()
    {
        _canvas.Children.Clear();
        _lines.Clear();
        _ports.Clear();
        if (_rule is not { } rule)
        {
            return;
        }

        // The size of a block follows from its text, and the places depend on the sizes.
        AddBlock(null);
        foreach (RuleStep step in RuleGraph.AllSteps(rule))
        {
            AddBlock(step);
        }

        RuleGraph.Arrange(rule, all: false, SizeOf);
        foreach (RuleBlock block in _ports.Keys)
        {
            Place(block, block.Step is null ? rule.X!.Value : block.Step.X!.Value, block.Step is null ? rule.Y!.Value : block.Step.Y!.Value);
        }

        DrawLines();
    }

    private BlockSize SizeOf(RuleStep? step) => _ports.Keys.FirstOrDefault(b => b.Step == step) is { } block ? new BlockSize(block.Width, block.Height) : RuleGraph.DefaultSize;

    private void AddBlock(RuleStep? step)
    {
        (string title, string text, string brush) = step switch
        {
            null => ("QUELLE", DescribeScope(_rule!.Scope), "AnWaSoft.Brush.Primary"),
            RuleBranch branch => ("WENN", RuleText.Describe(branch.Condition), "AnWaSoft.Brush.Accent"),
            RuleAction action => ("AKTION", RuleText.Describe(action, _editor!.AccountName), "AnWaSoft.Brush.Status.Ok"),
            _ => throw new InvalidOperationException("Unknown step."),
        };
        var label = new TextBlock { Text = title };
        label.SetResourceReference(StyleProperty, "AnWaSoft.Text.SectionLabel");
        FrameworkElement body = step is RuleBranch { Condition: var condition } ? ConditionList(condition, true) : new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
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
        block = new RuleBlock { Step = step, Select = () => Select(step, true), Content = new Grid { Children = { border } }, Width = Limit(step is null ? _rule!.Width : step.Width, RuleGraph.DefaultSize.Width, RuleBlock.MinBlockWidth), MinHeight = RuleBlock.MinBlockHeight, Cursor = Cursors.SizeAll, ToolTip = text, Focusable = true, FocusVisualStyle = null };
        block.SetResourceReference(ForegroundProperty, "MaterialDesign.Brush.Foreground");
        block.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        block.VerticalContentAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetName(block, $"{title}: {text}");
        block.GotKeyboardFocus += (_, _) => Frame(block);
        block.LostKeyboardFocus += (_, _) => Frame(block);
        Panel.SetZIndex(block, 1);
        _canvas.Children.Add(block);
        ((Grid)block.Content).Children.Add(CreateGrip(block));
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        block.Height = Limit(step is null ? _rule!.Height : step.Height, Math.Ceiling(block.DesiredSize.Height), RuleBlock.MinBlockHeight);

        var ports = new List<FrameworkElement>();
        foreach (RulePort port in RuleGraph.PortsOf(step))
        {
            ports.Add(AddPort(block, step, port));
        }

        _ports.Add(block, ports);
        Frame(block);
        LetMove(block);
    }

    private static double Limit(double? chosen, double automatic, double smallest) => chosen is { } size ? Math.Clamp(size, smallest, RuleBlock.MaxBlockSize) : automatic;

    /// <summary>The conditions one below the other, with the word that joins them; a group inside has its own frame.</summary>
    private static StackPanel ConditionList(RuleGroup group, bool isOutermost)
    {
        var list = new StackPanel();
        if (!isOutermost || group.Mode == RuleGroupMode.None)
        {
            var head = new TextBlock { Text = RuleText.Name(group.Mode), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            head.SetResourceReference(StyleProperty, "AnWaSoft.Text.Muted");
            list.Children.Add(head);
        }

        if (group.Items.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = RuleText.Describe(group), TextWrapping = TextWrapping.Wrap });
        }

        foreach (RuleCondition item in group.Items)
        {
            if (item != group.Items[0])
            {
                list.Children.Add(RuleEditor.Separator(group.Mode, 3));
            }

            if (item is RuleGroup inner)
            {
                var frame = new Border { Child = ConditionList(inner, false), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 4, 7, 5) };
                frame.SetResourceReference(Border.BorderBrushProperty, RuleEditor.BrushOf(inner.Mode));
                list.Children.Add(frame);
            }
            else
            {
                list.Children.Add(new TextBlock { Text = RuleText.Describe(item), TextWrapping = TextWrapping.Wrap });
            }
        }

        return list;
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
            Select(block.Step, true);
            if (e.ClickCount == 2)
            {
                ResetSize(block.Step);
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
                EndResize(block.Step);
            }
        };
        return grip;
    }

    private void Resize(RuleBlock block, double width, double height)
    {
        block.Width = Math.Clamp(Math.Round(width), RuleBlock.MinBlockWidth, RuleBlock.MaxBlockSize);
        block.Height = Math.Clamp(Math.Round(height), RuleBlock.MinBlockHeight, RuleBlock.MaxBlockSize);
        SetSize(block.Step, block.Width, block.Height);
        Place(block, Canvas.GetLeft(block), Canvas.GetTop(block));
        DrawLines();
    }

    private void SetSize(RuleStep? step, double? width, double? height)
    {
        if (step is null)
        {
            (_rule!.Width, _rule.Height) = (width, height);
        }
        else
        {
            (step.Width, step.Height) = (width, height);
        }
    }

    private void ResetSize(RuleStep? step)
    {
        SetSize(step, null, null);
        EndResize(step);
    }

    /// <summary>Draws again, so that no block covers another one, and keeps the keyboard at the block.</summary>
    private void EndResize(RuleStep? step) => Dispatcher.BeginInvoke(() =>
    {
        Draw();
        ShowDetails();
        _ports.Keys.FirstOrDefault(b => b.Step == step)?.Focus();
        _moved?.Invoke();
    });

    private Grid AddPort(RuleBlock block, RuleStep? step, RulePort port)
    {
        var dot = new Ellipse { StrokeThickness = 2 };
        dot.SetResourceReference(Shape.FillProperty, "MaterialDesign.Brush.Card.Background");
        dot.SetResourceReference(Shape.StrokeProperty, "AnWaSoft.Brush.Primary");
        var element = new Grid { Width = PortSize, Height = PortSize, Children = { dot }, Cursor = Cursors.Cross, Tag = port, Background = Brushes.Transparent, ToolTip = "Auf einen anderen Baustein ziehen, um ihn zu verbinden; ins Leere ziehen, um zu trennen" };
        Panel.SetZIndex(element, 2);
        _canvas.Children.Add(element);
        Path? line = null;
        element.MouseLeftButtonDown += (_, e) =>
        {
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
            RuleBlock? target = _ports.Keys.LastOrDefault(b => new Rect(Canvas.GetLeft(b) - 12, Canvas.GetTop(b) - 12, b.Width + 24, b.Height + 24).Contains(point));
            if (target is null || target.Step is not null)
            {
                Connect(step, port, target?.Step);
            }
        };
        return element;
    }

    private void LetMove(RuleBlock block)
    {
        Point? grip = null;
        bool hasMoved = false;
        block.MouseLeftButtonDown += (_, e) =>
        {
            block.Focus();
            Select(block.Step, true);
            grip = e.GetPosition(block);
            hasMoved = false;
            block.CaptureMouse();
            e.Handled = true;
        };
        block.MouseMove += (_, e) =>
        {
            Point point = e.GetPosition(_canvas);
            if (grip is { } start && (hasMoved || (e.GetPosition(block) - start).Length > 3))
            {
                hasMoved = true;
                MoveTo(block, point.X - start.X, point.Y - start.Y);
            }
        };
        block.LostMouseCapture += (_, _) =>
        {
            grip = null;
            if (hasMoved)
            {
                hasMoved = false;
                _moved?.Invoke();
            }
        };
        block.MouseLeftButtonUp += (_, _) => block.ReleaseMouseCapture();
    }

    private void MoveTo(RuleBlock block, double x, double y)
    {
        (x, y) = (Math.Max(0, Math.Round(x)), Math.Max(0, Math.Round(y)));
        if (block.Step is { } step)
        {
            (step.X, step.Y) = (x, y);
        }
        else
        {
            (_rule!.X, _rule.Y) = (x, y);
        }

        Place(block, x, y);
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
            RuleBlock from = _ports.Keys.First(b => b.Step == link.From), to = _ports.Keys.First(b => b.Step == link.To);
            Point start = OutputOf(from, link.Port);
            bool isWay = _way is not null && _way.ContainsKey(link.To.Id);
            Path line = CreateLine(start, new Point(Canvas.GetLeft(to), Canvas.GetTop(to) + PortHeight), isWay);
            _lines.Add(line);
            _canvas.Children.Add(line);
        }

        foreach (RuleBlock block in _ports.Keys.Where(b => b.Step is RuleBranch))
        {
            foreach (RulePort port in new[] { RulePort.Yes, RulePort.No })
            {
                Point output = OutputOf(block, port);
                var text = new TextBlock { Text = port == RulePort.Yes ? "ja" : "nein", IsHitTestVisible = false };
                text.SetResourceReference(StyleProperty, "AnWaSoft.Text.Muted");
                Canvas.SetLeft(text, output.X + 11);
                Canvas.SetTop(text, output.Y - 19);
                _lines.Add(text);
                _canvas.Children.Add(text);
            }
        }
    }

    private static Path CreateLine(Point from, Point to, bool strong)
    {
        var line = new Path { Data = Curve(from, to), StrokeThickness = strong ? 3.5 : 2, IsHitTestVisible = false };
        line.SetResourceReference(Shape.StrokeProperty, strong ? "AnWaSoft.Brush.Primary" : "AnWaSoft.Brush.TextMuted");
        return line;
    }

    private static PathGeometry Curve(Point from, Point to)
    {
        double bend = Math.Max(30, Math.Abs(to.X - from.X) / 2);
        return new PathGeometry([new PathFigure(from, [new BezierSegment(new Point(from.X + bend, from.Y), new Point(to.X - bend, to.Y), to, true)], false)]);
    }

    private static Point OutputOf(RuleBlock block, RulePort port) => new(Canvas.GetLeft(block) + block.Width,
        Canvas.GetTop(block) + port switch { RulePort.Yes => 28, RulePort.No => 66, _ => PortHeight });

    private void Frame(RuleBlock block)
    {
        var border = (Border)((Grid)block.Content).Children[0];
        bool isSelected = _hasSelection && block.Step == _selected;
        bool isWay = _way is not null && (block.Step is null || _way.ContainsKey(block.Step.Id));
        // Frame and padding always take the same room, so that a selected block needs no other size.
        double frame = isSelected || isWay || block.IsKeyboardFocused ? 2 : 1;
        border.BorderThickness = new Thickness(frame);
        border.Padding = new Thickness(2 - frame);
        border.SetResourceReference(Border.BorderBrushProperty, isSelected ? "AnWaSoft.Brush.Accent" : isWay || block.IsKeyboardFocused ? "AnWaSoft.Brush.Primary" : "MaterialDesign.Brush.Separator.Background");
        border.Opacity = _way is null || isWay ? 1 : 0.55;
    }

    private string DescribeScope(RuleScope scope)
    {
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

        if (!_hasSelection)
        {
            AddText("Einen Baustein anklicken, um ihn zu bearbeiten. Zum Verbinden vom Punkt am rechten Rand auf den nächsten Baustein ziehen.", "AnWaSoft.Text.Muted");
            return;
        }

        AddText(_selected switch { null => "Quelle", RuleBranch => "Wenn", _ => "Aktion" }, "AnWaSoft.Text.Value");
        _details.Children.Add(_selected switch
        {
            null => editor.ForScope(rule.Scope),
            RuleBranch branch => editor.ForCondition(branch.Condition),
            _ => editor.ForAction((RuleAction)_selected, rule.Scope.Place, null),
        });

        IReadOnlyList<RuleLink> links = RuleGraph.GetLinks(rule);
        RuleStep[] steps = [.. RuleGraph.AllSteps(rule)];
        foreach (RulePort port in RuleGraph.PortsOf(_selected))
        {
            RuleStep? from = _selected;
            Choice<RuleStep?>[] choices = [new(null, "– nichts –"), .. steps.Where(s => RuleGraph.WhyNot(rule, from, port, s) is null).Select(s => new Choice<RuleStep?>(s, Describe(s)))];
            _details.Children.Add(RuleEditor.Choose(port switch { RulePort.Yes => "Bei „ja“ weiter mit", RulePort.No => "Bei „nein“ weiter mit", _ => "Weiter mit" }, 300, choices,
                links.FirstOrDefault(l => l.From == from && l.Port == port)?.To, to => Connect(from, port, to)));
        }

        if (_selected is null ? rule.Width is not null : _selected.Width is not null)
        {
            RuleStep? sized = _selected;
            Button automatic = RuleEditor.Command("Größe dem Text anpassen", () => ResetSize(sized));
            automatic.HorizontalAlignment = HorizontalAlignment.Left;
            _details.Children.Add(automatic);
        }

        if (_selected is { } step)
        {
            Button delete = RuleEditor.Command("Baustein löschen", () => Remove(step));
            delete.HorizontalAlignment = HorizontalAlignment.Left;
            _details.Children.Add(delete);
        }

        string Describe(RuleStep step) => step is RuleBranch branch ? "Wenn " + RuleText.Describe(branch.Condition) : RuleText.Describe((RuleAction)step, editor.AccountName);

        void AddText(string text, string style)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            block.SetResourceReference(StyleProperty, style);
            _details.Children.Add(block);
        }
    }

    /// <summary>Shows changed texts in the blocks while the user types next to the graph.</summary>
    public void RefreshTexts() => Draw();

    #endregion

    #region Zoom

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            Zoom(_zoom.ScaleX + (e.Delta > 0 ? 0.1 : -0.1));
            e.Handled = true;
        }
    }

    private void Zoom(double value)
    {
        _zoom.ScaleX = _zoom.ScaleY = Math.Clamp(Math.Floor((value * 100) + 0.001) / 100, MinZoom, MaxZoom);
        ShowZoom();
    }

    private void Fit(double smallest)
    {
        if (_canvas is { Width: > 0, Height: > 0 } && _scroll.ActualWidth > 0)
        {
            Zoom(Math.Max(smallest, Math.Min(1, Math.Min((_scroll.ActualWidth - 4) / _canvas.Width, (_scroll.ActualHeight - 4) / _canvas.Height))));
            _scroll.ScrollToHome();
        }
    }

    private void ShowZoom() => _zoomText.Text = $"{_zoom.ScaleX * 100:N0} %";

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
