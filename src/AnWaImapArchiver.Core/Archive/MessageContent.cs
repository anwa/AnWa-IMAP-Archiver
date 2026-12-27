using System.Text;

using MimeKit;
using MimeKit.Text;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>An attachment of a message.</summary>
public sealed record MessageAttachment(int Index, string FileName);

/// <summary>The parts of a message that are shown and indexed.</summary>
public sealed record MessageContent(
    string? MessageId,
    string Subject,
    string Sender,
    string Recipients,
    DateTimeOffset? Date,
    string Body,
    IReadOnlyList<MessageAttachment> Attachments)
{
    private static readonly MessageContent s_unreadable = new(null, string.Empty, string.Empty, string.Empty, null, string.Empty, []);

    /// <summary>Reads a message file. A message that is not valid MIME gives empty values; its file is archived all the same.</summary>
    public static MessageContent Read(Stream stream)
    {
        try
        {
            using MimeMessage message = MimeMessage.Load(stream);
            return new MessageContent(
                message.MessageId,
                message.Subject ?? string.Empty,
                message.From.ToString(),
                string.Join(", ", new[] { message.To, message.Cc, message.Bcc }.Where(l => l.Count > 0)),
                message.Date == DateTimeOffset.MinValue ? null : message.Date,
                BodyOf(message),
                [.. AttachmentsOf(message).Select((entity, index) => new MessageAttachment(index, NameOf(entity, index)))]);
        }
        catch (FormatException)
        {
            return s_unreadable;
        }
    }

    public static MessageContent Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>Writes the decoded content of an attachment to a file.</summary>
    public static void SaveAttachment(string messagePath, int index, string targetPath)
    {
        using MimeMessage message = MimeMessage.Load(messagePath);
        MimeEntity entity = AttachmentsOf(message).ElementAt(index);
        using FileStream target = File.Create(targetPath);
        switch (entity)
        {
            case MessagePart { Message: { } inner }:
                inner.WriteTo(target);
                break;
            case MimePart { Content: { } content }:
                content.DecodeTo(target);
                break;
        }
    }

    /// <summary>Visible text of an HTML body, without scripts, styles and markup. Nothing is loaded from the internet.</summary>
    public static string HtmlToText(string html)
    {
        var text = new StringBuilder();
        var tokenizer = new HtmlTokenizer(new StringReader(html));
        string? skipUntil = null;
        while (tokenizer.ReadNextToken(out HtmlToken? token))
        {
            if (token is HtmlTagToken tag)
            {
                string name = tag.Name.ToLowerInvariant();
                if (skipUntil is not null)
                {
                    if (tag.IsEndTag && name == skipUntil)
                    {
                        skipUntil = null;
                    }
                }
                else if (!tag.IsEndTag && !tag.IsEmptyElement && name is "script" or "style" or "title")
                {
                    skipUntil = tag.IsEndTag ? null : name;
                }
                else if (name is "br" or "p" or "div" or "tr" or "li" or "table" or "h1" or "h2" or "h3" or "h4" or "blockquote")
                {
                    NewLine(text);
                }
                else if (name is "td" or "th")
                {
                    Space(text);
                }
            }
            else if (skipUntil is null && token is HtmlDataToken { Kind: HtmlTokenKind.Data } data)
            {
                foreach (char c in data.Data)
                {
                    if (char.IsWhiteSpace(c))
                    {
                        Space(text);
                    }
                    else
                    {
                        text.Append(c);
                    }
                }
            }
        }

        return text.ToString().Trim();

        static void Space(StringBuilder text)
        {
            if (text.Length > 0 && text[^1] is not (' ' or '\n'))
            {
                text.Append(' ');
            }
        }

        // At most one empty line in a row.
        static void NewLine(StringBuilder text)
        {
            while (text.Length > 0 && text[^1] == ' ')
            {
                text.Length--;
            }

            if (text.Length > 0 && !(text.Length > 1 && text[^1] == '\n' && text[^2] == '\n'))
            {
                text.Append('\n');
            }
        }
    }

    private static string BodyOf(MimeMessage message) =>
        message.TextBody is { } plain && !string.IsNullOrWhiteSpace(plain) ? plain.ReplaceLineEndings("\n").Trim()
        : message.HtmlBody is { } html ? HtmlToText(html)
        : string.Empty;

    private static IEnumerable<MimeEntity> AttachmentsOf(MimeMessage message) =>
        message.BodyParts.Where(p => p.IsAttachment || p is MessagePart || (p is MimePart { FileName.Length: > 0 } && p is not TextPart));

    private static string NameOf(MimeEntity entity, int index) => entity switch
    {
        MimePart { FileName: { Length: > 0 } name } => name,
        MessagePart { Message.Subject: { Length: > 0 } subject } => subject + ".eml",
        MessagePart => $"Nachricht {index + 1}.eml",
        _ => $"Anhang {index + 1}",
    };
}
