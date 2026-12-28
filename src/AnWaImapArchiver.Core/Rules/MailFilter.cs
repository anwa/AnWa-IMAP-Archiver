using System.Collections.Concurrent;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>A mail of the list with what is known about it: one on the server, or one of the archive.</summary>
public sealed class FilterMail
{
    /// <summary>The mailbox.</summary>
    public required string Identity { get; init; }

    public required MailFacts Facts { get; init; }

    /// <summary>The folder on the server, or null for an archived mail.</summary>
    public ServerFolder? Folder { get; init; }

    public uint Uid { get; init; }

    /// <summary>The file of an archived mail, relative to the archive.</summary>
    public string? ArchivePath { get; init; }

    /// <summary>Rows of the archive are created again by every search, but the file of a mail never changes.</summary>
    internal object Key => ArchivePath ?? (object)this;
}

/// <summary>Where a filter reads what the list does not know. <c>Sent</c> are the folders with sent mails on the server.</summary>
public sealed record FilterSources(MailArchive? Archive, MailboxSession? Session, IReadOnlyList<ServerFolder> Sent);

/// <summary>
/// Decides which mails of the list are shown. It has the blocks of a rule but only reads, and it remembers its results, so
/// that a mail is loaded once at most. Headers, text and contacts are only read when they decide.
/// </summary>
public sealed class MailFilter
{
    private const int BatchSize = 250;

    private readonly ILogger _logger;
    private readonly Rule _filter;
    private readonly RuleNeeds _needs;
    private readonly DateTimeOffset _now = DateTimeOffset.Now;
    private readonly ConcurrentDictionary<object, Answer> _results = new();
    private readonly ConcurrentDictionary<(string Identity, bool OnServer), Contacts> _contacts = new();

    /// <param name="filter">A filter without problems; it is copied.</param>
    public MailFilter(Rule filter, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!IsUsable(filter))
        {
            throw new ArgumentException("The filter is not complete.", nameof(filter));
        }

        _logger = logger;
        _filter = RuleStore.Copy([filter])[0];
        _needs = RuleNeeds.Of([_filter]);
    }

    /// <summary>Null means that something unknown decides.</summary>
    private readonly record struct Answer(bool? IsShown);

    private sealed record Contacts(IReadOnlySet<string>? Addresses);

    public string Name => _filter.Name;

    /// <summary>True for a filter that is complete.</summary>
    public static bool IsUsable(Rule filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return filter.IsFilter && RuleValidation.Check(filter).Count == 0;
    }

    /// <summary>
    /// Makes a new filter of a rule. It shows the mails for which the rule has an action, whatever that action is; the
    /// mailboxes and folders of the rule are left out, because a filter works on the list.
    /// </summary>
    public static Rule FromRule(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        Rule filter = RuleStore.Copy([rule])[0];
        filter.Id = Rule.NewId();
        filter.IsEnabled = false;
        filter.Scope = new RuleScope { Place = RulePlace.View };
        filter.Loose.Clear();
        filter.LooseConditions.Clear();
        Convert(filter.Steps);
        return filter;

        static void Convert(List<RuleStep> steps)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i] is RuleAction action)
                {
                    steps[i] = new RuleAction { Kind = RuleActionKind.Show, X = action.X, Y = action.Y };
                    steps.RemoveRange(i + 1, steps.Count - i - 1);
                }
                else if (steps[i] is RuleBranch branch)
                {
                    Convert(branch.Then);
                    Convert(branch.Else);
                }
            }
        }
    }

    /// <summary>True when the mail was tested. <paramref name="isShown"/> is null when something unknown decides.</summary>
    public bool TryGet(FilterMail mail, out bool? isShown)
    {
        ArgumentNullException.ThrowIfNull(mail);
        bool isKnown = _results.TryGetValue(mail.Key, out Answer answer);
        isShown = answer.IsShown;
        return isKnown;
    }

    /// <summary>
    /// Tests the mails that are not known yet. What was found stays when it is cancelled. <paramref name="progress"/> gets
    /// the number of tested mails while headers or texts are loaded.
    /// </summary>
    public async Task ApplyAsync(IReadOnlyList<FilterMail> mails, FilterSources sources, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mails);
        ArgumentNullException.ThrowIfNull(sources);
        var open = new List<(FilterMail Mail, MailFacts Facts)>();
        foreach (FilterMail mail in mails.Where(m => !_results.ContainsKey(m.Key)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            MailFacts facts = mail.Facts;
            if (_needs.Contacts)
            {
                facts = facts with { IsContact = MailFactsReader.IsContact(await GetContactsAsync(mail, sources, cancellationToken).ConfigureAwait(false), facts.Sender) };
            }

            if (Test(facts) is { } isShown)
            {
                _results[mail.Key] = new Answer(isShown);
            }
            else if (_needs.Text || _needs.Headers.Count > 0)
            {
                open.Add((mail, facts));
            }
            else
            {
                _results[mail.Key] = new Answer(null);
            }
        }

        int done = mails.Count - open.Count;
        foreach ((FilterMail mail, MailFacts facts) in open.Where(o => o.Mail.Folder is null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Keep(mail, sources.Archive is { } archive && mail.ArchivePath is { } path ? MailFactsReader.ReadFile(archive, path, facts, _needs, _logger) : facts);
        }

        foreach (IGrouping<ServerFolder, (FilterMail Mail, MailFacts Facts)> group in open.Where(o => o.Mail.Folder is not null).GroupBy(o => o.Mail.Folder!))
        {
            MailboxSession session = sources.Session ?? throw new ArgumentException("Mails on the server need a session.", nameof(sources));
            foreach ((FilterMail Mail, MailFacts Facts)[] batch in group.Chunk(BatchSize))
            {
                IReadOnlyDictionary<uint, IReadOnlyDictionary<string, string?>> headers = _needs.Headers.Count == 0 ? new Dictionary<uint, IReadOnlyDictionary<string, string?>>()
                    : await session.GetHeadersAsync(group.Key, [.. batch.Select(b => b.Mail.Uid)], _needs.Headers, cancellationToken).ConfigureAwait(false);
                foreach ((FilterMail mail, MailFacts known) in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    MailFacts facts = headers.TryGetValue(mail.Uid, out IReadOnlyDictionary<string, string?>? found) ? known with { Headers = found } : known;
                    if (_needs.Text && Test(facts) is null)
                    {
                        facts = facts with { Text = await LoadTextAsync(session, group.Key, mail.Uid, cancellationToken).ConfigureAwait(false) };
                    }

                    Keep(mail, facts);
                }
            }
        }

        void Keep(FilterMail mail, MailFacts facts)
        {
            _results[mail.Key] = new Answer(Test(facts));
            if (++done % 10 == 0 || done == mails.Count)
            {
                progress?.Report(done);
            }
        }
    }

    private bool? Test(MailFacts facts)
    {
        RuleWalk walk = RuleEvaluator.Walk(_filter, facts, _now);
        return walk.IsUnclear ? null : walk.Actions.Count > 0;
    }

    /// <summary>The text of a mail; reading never marks it as read. Null when it cannot be loaded.</summary>
    private async Task<string?> LoadTextAsync(MailboxSession session, ServerFolder folder, uint uid, CancellationToken cancellationToken)
    {
        try
        {
            if (await session.DownloadAsync(folder, uid, cancellationToken).ConfigureAwait(false) is not { } raw)
            {
                return null;
            }

            using var content = new MemoryStream(raw);
            return MessageContent.Read(content).Body;
        }
        catch (MailException ex) when (!ex.ConnectionLost)
        {
            _logger.LogWarning(ex, "The text of message {Uid} could not be loaded.", uid);
            return null;
        }
    }

    /// <summary>The addresses that the user of the mailbox has written to, or null when no sent mails are known.</summary>
    private async Task<IReadOnlySet<string>?> GetContactsAsync(FilterMail mail, FilterSources sources, CancellationToken cancellationToken)
    {
        (string, bool) key = (mail.Identity, mail.Folder is not null);
        if (_contacts.TryGetValue(key, out Contacts? known))
        {
            return known.Addresses;
        }

        HashSet<string>? contacts = sources.Archive is { } archive ? MailFactsReader.ReadContacts(archive, mail.Identity) : null;
        if (mail.Folder is not null && sources.Session is { } session)
        {
            foreach (ServerFolder sent in sources.Sent)
            {
                contacts ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                contacts.UnionWith((await session.GetMessagesAsync(sent, null, cancellationToken, withStructure: false).ConfigureAwait(false)).SelectMany(m => MailFactsReader.AddressesOf(m.Recipients)));
            }
        }

        _contacts[key] = new Contacts(contacts);
        return contacts;
    }
}
