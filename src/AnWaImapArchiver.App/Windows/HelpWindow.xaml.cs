using System.Windows.Controls;
using System.Windows.Input;

using AnWaImapArchiver.Core;

using AnWaSoft.Design.Wpf.Controls;

namespace AnWaImapArchiver.Windows;

/// <summary>The guide. It stays open next to the main window.</summary>
public partial class HelpWindow : ChromeWindow
{
    public HelpWindow()
    {
        InitializeComponent();
        TopicList.ItemsSource = HelpContent.Topics;
        TopicList.SelectedIndex = 0;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }

        base.OnKeyDown(e);
    }

    private void OnTopicSelected(object sender, SelectionChangedEventArgs e)
    {
        if (TopicList.SelectedItem is HelpTopic topic)
        {
            TitleText.Text = topic.Title;
            LineList.ItemsSource = topic.Lines;
            Scroller.ScrollToTop();
        }
    }
}
