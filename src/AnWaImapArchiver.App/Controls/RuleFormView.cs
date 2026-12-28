using System.Windows;
using System.Windows.Controls;

using AnWaImapArchiver.Core.Rules;

namespace AnWaImapArchiver.Controls;

/// <summary>A rule as nested fields: if, then, else.</summary>
public sealed class RuleFormView : UserControl
{
    private readonly StackPanel _panel = new() { Margin = new Thickness(0, 0, 12, 0) };

    public RuleFormView()
    {
        Focusable = false;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = _panel };
    }

    /// <summary>Builds the fields again. <paramref name="changed"/> is called after a change of the steps.</summary>
    public void Show(Rule? rule, RuleEditor editor, Action changed)
    {
        _panel.Children.Clear();
        if (rule is null)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(editor);
        RuleGraph.Normalize(rule);
        editor.Start(rule);
        _panel.Children.Add(Label("GILT FÜR"));
        _panel.Children.Add(editor.ForScope(rule.Scope));
        _panel.Children.Add(Steps(rule.Steps, rule.Scope.Place));
        if (rule.Loose.Count + rule.LooseConditions.Count > 0)
        {
            var hint = new TextBlock { Text = "Weitere Bausteine sind nicht verbunden. Sie stehen nur unter „Grafisch“.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            hint.SetResourceReference(StyleProperty, "AnWaSoft.Text.Muted");
            _panel.Children.Add(hint);
        }

        StackPanel Steps(List<RuleStep> steps, RulePlace place)
        {
            var list = new StackPanel();
            foreach (RuleStep step in steps)
            {
                list.Children.Add(step is RuleBranch branch ? Branch(branch, steps, place) : editor.ForAction((RuleAction)step, place, () => steps.Remove(step)));
            }

            // After a branch or a place for the mail nothing can follow; a flag is put before it.
            int end = steps.FindIndex(s => s is RuleBranch or RuleAction { IsPlacement: true });
            var commands = new WrapPanel();
            commands.Children.Add(RuleEditor.Command("+ Aktion", () =>
            {
                steps.Insert(end < 0 ? steps.Count : end, new RuleAction { Kind = end < 0 ? RuleActionKind.Move : place == RulePlace.Server ? RuleActionKind.Flag : RuleActionKind.Keep });
                changed();
            }));
            if (end < 0)
            {
                commands.Children.Add(RuleEditor.Command("+ Wenn", () =>
                {
                    steps.Add(NewBranch());
                    changed();
                }));
            }

            commands.Visibility = end >= 0 && place == RulePlace.Archive ? Visibility.Collapsed : Visibility.Visible;
            list.Children.Add(commands);
            return list;
        }

        Border Branch(RuleBranch branch, List<RuleStep> steps, RulePlace place)
        {
            var content = new StackPanel();
            var head = new DockPanel();
            Button remove = RuleEditor.Command("Wenn entfernen", () =>
            {
                RuleGraph.Remove(rule, branch);
                changed();
            });
            DockPanel.SetDock(remove, Dock.Right);
            head.Children.Add(remove);
            head.Children.Add(Label("WENN"));
            content.Children.Add(head);
            content.Children.Add(editor.ForCondition(branch.Condition));
            content.Children.Add(Label("DANN"));
            content.Children.Add(Steps(branch.Then, place));
            content.Children.Add(Label("SONST"));
            content.Children.Add(Steps(branch.Else, place));
            var card = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 10, 6), Margin = new Thickness(0, 8, 0, 8) };
            card.SetResourceReference(Border.BorderBrushProperty, "MaterialDesign.Brush.Separator.Background");
            return card;
        }
    }

    /// <summary>A branch with a first condition to fill in.</summary>
    public static RuleBranch NewBranch() => new() { Condition = new RuleGroup { Items = [new RuleCheck { Property = RuleProperty.Subject }] } };

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(0, 6, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(StyleProperty, "AnWaSoft.Text.SectionLabel");
        return label;
    }
}
