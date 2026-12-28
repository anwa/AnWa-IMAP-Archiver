using System.Windows;
using System.Windows.Controls;

using AnWaSoft.Design.Wpf.Controls;

namespace AnWaImapArchiver.Windows;

/// <summary>Asks for the folder that rules use instead of one that is removed from the structure.</summary>
public partial class ReplaceFolderDialog : ChromeWindow
{
    public ReplaceFolderDialog(string folder, IReadOnlyList<string> rules, IReadOnlyList<string> folders)
    {
        ArgumentNullException.ThrowIfNull(rules);
        InitializeComponent();
        IntroText.Text = (rules.Count == 1 ? "Eine Regel verwendet" : $"{rules.Count} Regeln verwenden") + $" „{folder}“ oder einen Unterordner davon. Welcher Ordner soll dort stattdessen stehen? In den Konten ändert sich nichts.";
        RuleText.Text = string.Join(", ", rules.Take(10)) + (rules.Count > 10 ? $" und {rules.Count - 10} weitere" : string.Empty);
        FolderBox.ItemsSource = folders;
    }

    public string? Replacement => FolderBox.SelectedItem as string;

    private void OnFolderChanged(object sender, SelectionChangedEventArgs e) => OkButton.IsEnabled = Replacement is not null;

    private void OnOkClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
