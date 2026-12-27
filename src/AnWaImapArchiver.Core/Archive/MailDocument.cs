using System.Text.RegularExpressions;

using MimeKit;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>An image or other part that belongs to the HTML text of a mail.</summary>
public sealed record InlinePart(string ContentType, byte[] Data);

/// <summary>
/// A complete mail for the mail view. <c>Html</c> is the original HTML text, in which references to parts of the mail
/// point to <see cref="Host"/>; the view answers them from <c>InlineParts</c> and blocks everything else.
/// </summary>
public sealed partial record MailDocument(byte[] Raw, MessageContent Content, string? Html, IReadOnlyDictionary<string, InlinePart> InlineParts)
{
    /// <summary>A host name that can never exist (RFC 2606), so that nothing leaves the computer.</summary>
    public const string Host = "https://mail.invalid/";

    public const string PartPrefix = Host + "cid/";

    /// <summary>True when the HTML text refers to pictures on the internet.</summary>
    public bool HasRemoteContent => Html is not null && RemoteReference().IsMatch(Html);

    public static MailDocument Load(byte[] raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        MessageContent content = MessageContent.Read(new MemoryStream(raw));
        try
        {
            using MimeMessage message = MimeMessage.Load(new MemoryStream(raw));
            if (message.HtmlBody is not { } html || string.IsNullOrWhiteSpace(html))
            {
                return new MailDocument(raw, content, null, new Dictionary<string, InlinePart>());
            }

            var parts = new Dictionary<string, InlinePart>(StringComparer.OrdinalIgnoreCase);
            foreach (MimePart part in message.BodyParts.OfType<MimePart>().Where(p => p.ContentId is { Length: > 0 } && p.Content is not null))
            {
                using var data = new MemoryStream();
                part.Content!.DecodeTo(data);
                parts.TryAdd(part.ContentId!, new InlinePart(part.ContentType.MimeType, data.ToArray()));
            }

            string rewritten = PartReference().Replace(ActiveElement().Replace(html, string.Empty), m => PartPrefix + Uri.EscapeDataString(Uri.UnescapeDataString(m.Groups[1].Value)));
            return new MailDocument(raw, content, rewritten, parts);
        }
        catch (FormatException)
        {
            return new MailDocument(raw, content, null, new Dictionary<string, InlinePart>());
        }
    }

    /// <summary>Elements that open connections or change the address of the page.</summary>
    [GeneratedRegex("""<(link|base|meta)\b[^>]*>""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ActiveElement();

    [GeneratedRegex("""\bcid:([^"'\s)>]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PartReference();

    [GeneratedRegex("""(src|background|srcset)\s*=\s*["']?\s*(https?:)?//(?!mail\.invalid/)|url\(\s*["']?\s*(https?:)?//(?!mail\.invalid/)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RemoteReference();
}
