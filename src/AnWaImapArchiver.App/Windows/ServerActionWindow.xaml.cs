using System.Windows;

using AnWaImapArchiver.Help;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;

namespace AnWaImapArchiver.Windows;

/// <summary>Asks for the options of an operation on the server and confirms it: archiving or permanent deletion.</summary>
public partial class ServerActionWindow : ChromeWindow
{
    private readonly bool _archive;
    private readonly long? _size;

    private ServerActionWindow(bool archive, string scope, long? size)
    {
        _archive = archive;
        _size = size;
        InitializeComponent();
        Title = archive ? "Mails archivieren" : "Endgültig vom Server löschen";
        ScopeText.Text = scope;
        if (!archive)
        {
            HelpContext.SetTopic(this, "endgültig-löschen");
            DeleteBox.Visibility = Visibility.Collapsed;
            CancelButton.IsDefault = true;
        }

        Update();
    }

    /// <summary>True when the mails are deleted on the server.</summary>
    public bool DeleteOnServer => !_archive || DeleteBox.IsChecked == true;

    public bool DeleteEmptyFolders => DeleteOnServer && FoldersBox.IsChecked == true;

    /// <summary><paramref name="size"/> is the size of the mails on the server, or null when it is not known.</summary>
    public static ServerActionWindow ForArchiving(Window owner, string scope, long? size) => new(true, scope, size) { Owner = owner };

    public static ServerActionWindow ForDeletion(Window owner, string scope, long size) => new(false, scope, size) { Owner = owner };

    private void Update()
    {
        FoldersBox.IsEnabled = DeleteOnServer;
        StartButton.Content = !_archive ? "Endgültig löschen" : DeleteOnServer ? "Ins Archiv verschieben" : "Ins Archiv kopieren";
        string folders = DeleteEmptyFolders
            ? " Vollständig ausgewählte Ordner werden gelöscht, wenn sie danach leer sind; Posteingang und Systemordner bleiben immer."
            : " Die Ordner bleiben auf dem Server stehen.";
        if (DeleteOnServer && _size is > 0 and var size)
        {
            folders += $" Durch das Löschen der Mails werden {Format.Size(size)} auf dem Server frei.";
        }

        ExplanationText.Text = !_archive
            ? "Die Mails werden ohne Umweg über den Papierkorb gelöscht. Das kann nicht rückgängig gemacht werden. Kopien im Archiv bleiben erhalten." + folders
            : DeleteOnServer
                ? "Jede Mail wird erst dann vom Server gelöscht, wenn ihre Kopie mit allen Anhängen im Archiv liegt und geprüft ist. Lässt sich das nicht bestätigen, bleibt die Mail auf dem Server." + folders
                : "Die Mails werden ins Archiv kopiert. Auf dem Server ändert sich nichts, dort wird kein Speicherplatz frei.";
    }

    private void OnOptionClick(object sender, RoutedEventArgs e) => Update();

    private void OnStartClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
