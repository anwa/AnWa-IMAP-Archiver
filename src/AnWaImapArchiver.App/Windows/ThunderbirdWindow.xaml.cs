using System.Windows;

using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Thunderbird;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;

namespace AnWaImapArchiver.Windows;

/// <summary>An account of Thunderbird in the dialog, with the matching account of this program or null.</summary>
public sealed class ThunderbirdItem(ThunderbirdAccount account, long size, MailAccount? match)
{
    public ThunderbirdAccount Account { get; } = account;

    public long Size { get; } = size;

    public MailAccount? Match { get; } = match;

    public string Name { get; } = account.UserName;

    public string Detail { get; } = $"{account.Host}, {Format.Size(size)} auf diesem PC"
        + (match is null ? " – hier nicht als Konto eingerichtet, graue Ordner können nicht entfernt werden" : string.Empty);

    public bool IsChecked { get; set; }
}

/// <summary>Asks which accounts of Thunderbird are cleaned up and how.</summary>
public partial class ThunderbirdWindow : ChromeWindow
{
    private readonly IReadOnlyList<ThunderbirdItem> _items;

    public ThunderbirdWindow(IReadOnlyList<ThunderbirdItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items;
        foreach (ThunderbirdItem item in items)
        {
            item.IsChecked = items.Count == 1 || item.Match is not null;
        }

        InitializeComponent();
        AccountsLabel.Text = items.Count == 1 ? "Konto in Thunderbird" : "Konten in Thunderbird";
        AccountList.ItemsSource = items;
        SubscriptionsBox.IsChecked = items.Any(i => i.Match is not null);
        Update();
    }

    public IReadOnlyList<ThunderbirdItem> Selected => [.. _items.Where(i => i.IsChecked)];

    public bool RemoveSubscriptions => SubscriptionsBox.IsEnabled && SubscriptionsBox.IsChecked == true;

    public bool ResetCache => CacheBox.IsChecked == true;

    private void Update()
    {
        SubscriptionsBox.IsEnabled = Selected.Any(i => i.Match is not null);
        StartButton.IsEnabled = Selected.Count > 0 && (RemoveSubscriptions || ResetCache);
        CacheText.Text = $"Thunderbird lädt Ordner und Mails neu vom Server, bis zu {Format.Size(Selected.Sum(i => i.Size))}. Die bisherige Kopie bleibt als Sicherung auf diesem PC und belegt weiter Platz. "
            + "Filter, Passwörter und „Lokale Ordner“ bleiben erhalten; Spalten und Sortierung einzelner Ordner können zurückgesetzt werden.";
    }

    private void OnOptionClick(object sender, RoutedEventArgs e) => Update();

    private void OnStartClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
