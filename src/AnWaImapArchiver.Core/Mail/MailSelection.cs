namespace AnWaImapArchiver.Core.Mail;

/// <summary>
/// Mails of a server folder that the user has chosen. <c>UidValidity</c> and <c>Uids</c> come from what the user has
/// seen; both are null for a run that takes whatever the folder holds. <c>IsWholeFolder</c> allows the folder itself to
/// be deleted when it is empty afterwards.
/// </summary>
public sealed record MailSelection(MailFolder Folder, uint? UidValidity, IReadOnlySet<uint>? Uids, bool IsWholeFolder);

/// <summary>Messages of a folder with their sizes, and which of them are selected.</summary>
public sealed class FolderContents(IReadOnlyDictionary<long, long> sizes)
{
    private readonly HashSet<long> _selected = [];
    private bool _whole;

    public int Count => sizes.Count;

    public long Size { get; } = sizes.Values.Sum();

    public IReadOnlySet<long> Selected => _selected;

    public long SelectedSize => _selected.Sum(k => sizes[k]);

    /// <summary>True when the whole folder is selected, false when nothing is, and null for a part. An empty folder can be selected, too.</summary>
    public bool? State => _whole || (Count > 0 && _selected.Count == Count) ? true : _selected.Count == 0 ? false : null;

    /// <summary>True when the folder itself was selected, not only all of its messages.</summary>
    public bool IsWhole => _whole;

    public bool Contains(long message) => _selected.Contains(message);

    public void SelectAll(bool selected)
    {
        _whole = selected;
        _selected.Clear();
        if (selected)
        {
            _selected.UnionWith(sizes.Keys);
        }
    }

    public void Select(long message, bool selected)
    {
        if (!sizes.ContainsKey(message))
        {
            return;
        }

        if (selected)
        {
            _selected.Add(message);
        }
        else
        {
            _selected.Remove(message);
            _whole = false;
        }
    }
}
