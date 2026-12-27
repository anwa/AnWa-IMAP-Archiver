using System.Windows;

using AnWaSoft.Design.Wpf.Controls;

namespace AnWaImapArchiver.Windows;

/// <summary>Asks for the options of an operation on the server and confirms it: archiving or permanent deletion.</summary>
public partial class ServerActionWindow : ChromeWindow
{
    private readonly bool _archive;

    private ServerActionWindow(bool archive, string scope)
    {
        _archive = archive;
        InitializeComponent();
        Title = archive ? "Mails archivieren" : "Endgültig vom Server löschen";
        ScopeText.Text = scope;
        if (!archive)
        {
            DeleteBox.Visibility = Visibility.Collapsed;
            CancelButton.IsDefault = true;
        }

        Update();
    }

    /// <summary>True when the mails are deleted on the server.</summary>
    public bool DeleteOnServer => !_archive || DeleteBox.IsChecked == true;

    public bool DeleteEmptyFolders => DeleteOnServer && FoldersBox.IsChecked == true;

    public static ServerActionWindow ForArchiving(Window owner, string scope) => new(true, scope) { Owner = owner };

    public static ServerActionWindow ForDeletion(Window owner, string scope) => new(false, scope) { Owner = owner };

    private void Update()
    {
        FoldersBox.IsEnabled = DeleteOnServer;
        StartButton.Content = !_archive ? "Endgültig löschen" : DeleteOnServer ? "Ins Archiv verschieben" : "Ins Archiv kopieren";
        string folders = DeleteEmptyFolders
            ? " Vollständig ausgewählte Ordner werden gelöscht, wenn sie danach leer sind; Posteingang und Systemordner bleiben immer."
            : " Die Ordner bleiben auf dem Server stehen.";
        ExplanationText.Text = !_archive
            ? "Die Mails werden ohne Umweg über den Papierkorb gelöscht. Das kann nicht rückgängig gemacht werden. Kopien im Archiv bleiben erhalten." + folders
            : DeleteOnServer
                ? "Jede Mail wird erst dann vom Server gelöscht, wenn ihre Kopie mit allen Anhängen im Archiv liegt und geprüft ist. Lässt sich das nicht bestätigen, bleibt die Mail auf dem Server." + folders
                : "Die Mails werden ins Archiv kopiert. Auf dem Server ändert sich nichts.";
    }

    private void OnOptionClick(object sender, RoutedEventArgs e) => Update();

    private void OnStartClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
