using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Text;

namespace Ticketline.Api.Mail.Inbound;

/// <summary>
/// Reads an inbound email into a <see cref="ParsedInboundEmail"/>. It never throws for bad input: a message that
/// can't be read, or that breaks a limit, comes back with <see cref="ParsedInboundEmail.Problems"/> saying why.
/// </summary>
public static partial class InboundEmailParser
{
    private const int SubjectMaxLength = 500;
    private const int DisplayNameMaxLength = 200;
    private const int AddressMaxLength = 254;
    private const int MessageIdMaxLength = 500;
    private const int FileNameMaxLength = 200;

    /// <summary>Parses raw MIME from <paramref name="raw"/>, refusing anything over <see cref="InboundLimits.MaxRawBytes"/>.</summary>
    public static ParsedInboundEmail ParseRaw(Stream raw, InboundLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(raw);
        limits ??= InboundLimits.Default;

        if (raw.CanSeek && raw.Length - raw.Position > limits.MaxRawBytes)
        {
            return new ParsedInboundEmail { Problems = InboundProblems.TooLarge };
        }

        var options = ParserOptions.Default.Clone();

        // One level past the limit, so anything nested deeper still shows up (as a leaf) and is caught below.
        options.MaxMimeDepth = limits.MaxDepth + 1;
        options.MaxHeaderLength = limits.MaxHeaderLength;

        try
        {
            using var limited = new LimitedReadStream(raw, limits.MaxRawBytes);
            var message = MimeMessage.Load(options, limited, MimeContentStorage.Memory);
            return Parse(message, limits);
        }
        catch (RawMessageTooLargeException)
        {
            return new ParsedInboundEmail { Problems = InboundProblems.TooLarge };
        }
        catch (Exception error) when (IsHeaderTooLong(error))
        {
            return new ParsedInboundEmail { Problems = InboundProblems.HeaderTooLong };
        }
        catch (Exception error) when (error is FormatException or ParseException or ArgumentException or InvalidOperationException or IOException or DecoderFallbackException)
        {
            return new ParsedInboundEmail { Problems = InboundProblems.Malformed };
        }
    }

    /// <summary>Reads an already-parsed message.</summary>
    public static ParsedInboundEmail Parse(MimeMessage message, InboundLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        limits ??= InboundLimits.Default;

        var problems = CheckStructure(message, limits);
        var injected = false;

        var from = CleanAddresses(message.From, ref problems, ref injected).FirstOrDefault();
        if (from is null)
        {
            problems |= InboundProblems.NoSender;
        }

        var subject = InboundText.CleanHeaderText(SafeHeader(() => message.Subject), SubjectMaxLength, out var subjectInjected);
        injected |= subjectInjected;

        var messageId = CleanMessageId(SafeHeader(() => message.MessageId));
        var inReplyTo = CleanMessageId(SafeHeader(() => message.InReplyTo));
        var references = SafeList(() => message.References)
            .Select(CleanMessageId)
            .OfType<string>()
            .TakeLast(limits.MaxReferences)
            .ToList();

        var parsed = new ParsedInboundEmail
        {
            From = from,
            ReplyTo = CleanAddresses(message.ReplyTo, ref problems, ref injected),
            To = CleanAddresses(message.To, ref problems, ref injected),
            Cc = CleanAddresses(message.Cc, ref problems, ref injected),
            Subject = subject,
            NormalisedSubject = NormaliseSubject(subject),
            SubjectTicketTag = SubjectTag(subject),
            MessageId = messageId,
            InReplyTo = inReplyTo,
            References = references,
            ReferencedMessageIds = ReferencedInOrder(inReplyTo, references),
            ReplyTokens = FindReplyTokens(message),
            Automation = DetectAutomation(message, subject, from),
        };

        if (injected)
        {
            problems |= InboundProblems.HeaderInjection;
        }

        // A structurally broken message is reported without spending anything on its body.
        if ((problems & ParsedInboundEmail.FatalProblems & ~InboundProblems.NoSender) != 0)
        {
            return parsed with { Problems = problems };
        }

        var isForward = IsForwardSubject(subject);
        var (text, reply, cut, bodyProblems, forwardInBody) = ReadBody(message, limits, isForward);
        isForward |= forwardInBody;
        problems |= bodyProblems;

        return parsed with
        {
            Problems = problems,
            IsForward = isForward,
            Text = text,
            ReplyText = reply,
            ReplyCut = cut,
            Attachments = ReadAttachments(message),
            Bounce = parsed.Automation.HasFlag(InboundAutomation.Bounce) ? ReadBounce(message) : null,
        };
    }

    /// <summary>"Re: Fwd: AW: [TL-12] Printer jams" → "Printer jams".</summary>
    public static string NormaliseSubject(string subject)
    {
        var current = subject.Trim();
        while (true)
        {
            var next = ReplyPrefixPattern().Replace(current, "", 1).Trim();
            next = SubjectTagPattern().Replace(next, "", 1).Trim();
            if (next == current)
            {
                return MultipleSpacesPattern().Replace(current, " ");
            }

            current = next;
        }
    }

    private static int? SubjectTag(string subject)
    {
        var match = SubjectTagPattern().Match(subject);
        return match.Success && int.TryParse(match.Groups["id"].ValueSpan, out var id) && id > 0 ? id : null;
    }

    private static bool IsForwardSubject(string subject) => ForwardPrefixPattern().IsMatch(subject.TrimStart());

    private static InboundProblems CheckStructure(MimeMessage message, InboundLimits limits)
    {
        var problems = InboundProblems.None;
        var headers = 0;
        var parts = 0;

        void CountHeaders(HeaderList list)
        {
            headers += list.Count;
            foreach (var header in list)
            {
                if (header.RawValue.Length + header.Field.Length + 1 > limits.MaxHeaderLength)
                {
                    problems |= InboundProblems.HeaderTooLong;
                }
            }
        }

        CountHeaders(message.Headers);

        // Iterative, so a deep tree can't exhaust the stack here.
        var pending = new Stack<(MimeEntity Entity, int Depth)>();
        if (message.Body is not null)
        {
            pending.Push((message.Body, 1));
        }

        while (pending.Count > 0)
        {
            var (entity, depth) = pending.Pop();
            parts++;
            if (depth > limits.MaxDepth)
            {
                problems |= InboundProblems.TooDeep;
                break;
            }

            if (parts > limits.MaxParts)
            {
                problems |= InboundProblems.TooManyParts;
                break;
            }

            CountHeaders(entity.Headers);
            if (entity is Multipart multipart)
            {
                foreach (var child in multipart)
                {
                    pending.Push((child, depth + 1));
                }
            }
            else if (entity is MessagePart { Message: { } inner })
            {
                CountHeaders(inner.Headers);
                if (inner.Body is not null)
                {
                    pending.Push((inner.Body, depth + 1));
                }
            }
        }

        if (headers > limits.MaxHeaders)
        {
            problems |= InboundProblems.TooManyHeaders;
        }

        return problems;
    }

    private static (string Text, string Reply, ReplyCut Cut, InboundProblems Problems, bool ForwardInBody) ReadBody(
        MimeMessage message, InboundLimits limits, bool isForward)
    {
        var problems = InboundProblems.None;
        string? plain = null;
        string? html = null;
        try
        {
            plain = message.GetTextBody(TextFormat.Plain);
            if (plain is null)
            {
                html = message.HtmlBody;
            }
        }
        catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException or DecoderFallbackException or NotSupportedException)
        {
            problems |= InboundProblems.BodyUndecodable;
        }

        string text;
        string? replySource;
        var htmlQuote = false;
        if (plain is not null)
        {
            text = InboundText.NormaliseBody(plain);
            replySource = text;
        }
        else if (html is not null)
        {
            if (html.Length > limits.MaxHtmlCharacters)
            {
                html = html[..limits.MaxHtmlCharacters];
                problems |= InboundProblems.BodyTruncated;
            }

            var (htmlText, htmlReply) = HtmlToText.Convert(html);
            text = htmlText;
            htmlQuote = htmlReply is not null && !isForward;
            replySource = htmlQuote ? htmlReply : htmlText;
        }
        else
        {
            text = "";
            replySource = "";
        }

        var forwardInBody = !isForward && ForwardedBlockPattern().IsMatch(text) && !ReplyMarkerAbove(text);
        var (reply, cut) = ReplyTextExtractor.Extract(replySource ?? "", isForward || forwardInBody);
        if (htmlQuote)
        {
            cut |= ReplyCut.HtmlQuote;
        }

        if (reply.Length == 0 && text.Length > 0)
        {
            reply = text;
            cut |= ReplyCut.FellBackToFullText;
        }

        text = InboundText.Truncate(text, limits.MaxBodyCharacters, out var textCut);
        reply = InboundText.Truncate(reply, limits.MaxBodyCharacters, out var replyCut);
        if (textCut || replyCut)
        {
            problems |= InboundProblems.BodyTruncated;
        }

        return (text, reply, cut, problems, forwardInBody);
    }

    /// <summary>True when our own marker comes before the forwarded block, so this is a reply that quotes a forward.</summary>
    private static bool ReplyMarkerAbove(string text)
    {
        var marker = text.IndexOf(ReplyTextExtractor.ReplyMarker, StringComparison.OrdinalIgnoreCase);
        var forward = ForwardedBlockPattern().Match(text);
        return marker >= 0 && forward.Success && marker < forward.Index;
    }

    private static List<InboundAttachment> ReadAttachments(MimeMessage message)
    {
        var attachments = new List<InboundAttachment>();
        var textBody = SafeEntity(() => message.BodyParts.OfType<TextPart>().FirstOrDefault(p => !p.IsAttachment && p.IsPlain));
        var htmlBody = SafeEntity(() => message.BodyParts.OfType<TextPart>().FirstOrDefault(p => !p.IsAttachment && p.IsHtml));

        foreach (var entity in SafeList(() => message.BodyParts))
        {
            switch (entity)
            {
                case MessagePart forwarded:
                    attachments.Add(new InboundAttachment(
                        CleanFileName(forwarded.ContentDisposition?.FileName ?? forwarded.ContentType.Name, "forwarded-message.eml"),
                        "message/rfc822",
                        MeasureMessage(forwarded),
                        IsInline: false,
                        ContentId: null,
                        OpenContent: () => WriteMessage(forwarded)));
                    break;

                case MimePart part when !ReferenceEquals(part, textBody) && !ReferenceEquals(part, htmlBody):
                    // Plain or HTML parts that aren't attachments are alternative bodies, not files.
                    if (part is TextPart { IsAttachment: false } && part.ContentDisposition?.FileName is null)
                    {
                        break;
                    }

                    attachments.Add(new InboundAttachment(
                        CleanFileName(part.FileName, "attachment"),
                        part.ContentType.MimeType.ToLowerInvariant(),
                        MeasurePart(part),
                        IsInline: !part.IsAttachment,
                        ContentId: CleanMessageId(part.ContentId),
                        OpenContent: () => DecodePart(part)));
                    break;
            }
        }

        return attachments;
    }

    private static long MeasurePart(MimePart part)
    {
        try
        {
            using var counter = new CountingStream();
            part.Content?.DecodeTo(counter);
            return counter.Length;
        }
        catch (Exception error) when (error is FormatException or IOException or InvalidOperationException)
        {
            return 0;
        }
    }

    private static long MeasureMessage(MessagePart part)
    {
        try
        {
            using var counter = new CountingStream();
            part.Message?.WriteTo(counter);
            return counter.Length;
        }
        catch (Exception error) when (error is FormatException or IOException or InvalidOperationException)
        {
            return 0;
        }
    }

    private static Stream DecodePart(MimePart part)
    {
        var output = new MemoryStream();
        part.Content?.DecodeTo(output);
        output.Position = 0;
        return output;
    }

    private static Stream WriteMessage(MessagePart part)
    {
        var output = new MemoryStream();
        part.Message?.WriteTo(output);
        output.Position = 0;
        return output;
    }

    /// <summary>A file name that's safe to show and to put in a download header: no folders, controls or reserved characters.</summary>
    public static string CleanFileName(string? name, string fallback)
    {
        var clean = InboundText.CleanHeaderText(name, 4 * 1024, out _);
        clean = clean.Replace('\\', '/');
        clean = clean[(clean.LastIndexOf('/') + 1)..];
        clean = FileNameReservedPattern().Replace(clean, "_").Trim().Trim('.', ' ');
        if (clean.Length == 0)
        {
            return fallback;
        }

        if (clean.Length > FileNameMaxLength)
        {
            var extension = Path.GetExtension(clean);
            extension = extension.Length is > 1 and <= 10 ? extension : "";
            clean = clean[..(FileNameMaxLength - extension.Length)] + extension;
        }

        return clean;
    }

    private static InboundAutomation DetectAutomation(MimeMessage message, string subject, InboundAddress? from)
    {
        var automation = InboundAutomation.None;
        var headers = message.Headers;

        var autoSubmitted = headers["Auto-Submitted"]?.Trim();
        if (!string.IsNullOrEmpty(autoSubmitted) && !autoSubmitted.StartsWith("no", StringComparison.OrdinalIgnoreCase))
        {
            automation |= InboundAutomation.AutoSubmitted;
        }

        var precedence = headers["Precedence"]?.Trim().ToLowerInvariant();
        if (precedence is "bulk" or "junk" or "list" or "auto_reply")
        {
            automation |= InboundAutomation.BulkPrecedence;
        }

        if (headers.Contains("X-Autoreply") || headers.Contains("X-Autorespond") || headers.Contains("X-Autoresponder"))
        {
            automation |= InboundAutomation.AutoReplyHeader;
        }

        if (AutoReplySubjectPattern().IsMatch(subject))
        {
            automation |= InboundAutomation.AutoReplySubject;
        }

        if (headers.Contains("List-Id") || headers.Contains("List-Unsubscribe"))
        {
            automation |= InboundAutomation.MailingList;
        }

        var isReport = message.Body is MultipartReport { ReportType: { } type }
            && type.Equals("delivery-status", StringComparison.OrdinalIgnoreCase);
        var localPart = from?.Address.Split('@')[0];
        var nullSender = headers["Return-Path"]?.Trim() is "<>" or "";
        if (isReport
            || localPart is not null && (localPart.Equals("mailer-daemon", StringComparison.OrdinalIgnoreCase) || localPart.Equals("postmaster", StringComparison.OrdinalIgnoreCase))
            || nullSender && headers.Contains("Return-Path"))
        {
            automation |= InboundAutomation.Bounce;
        }

        return automation;
    }

    private static BounceReport? ReadBounce(MimeMessage message)
    {
        try
        {
            var status = message.BodyParts.OfType<MessageDeliveryStatus>().FirstOrDefault();
            var recipientFields = status?.StatusGroups.Skip(1).FirstOrDefault();

            string? Field(string name) => recipientFields?[name] is { } value
                ? InboundText.CleanHeaderText(value, 500, out _)
                : null;

            string? originalId = null;
            foreach (var entity in message.BodyParts)
            {
                // The returned original, whole (message/rfc822) or headers only (text/rfc822-headers, also a MessagePart).
                if (entity is MessagePart { Message: { } original })
                {
                    originalId = CleanMessageId(original.MessageId);
                    break;
                }
            }

            var finalRecipient = Field("Final-Recipient");
            var semicolon = finalRecipient?.IndexOf(';') ?? -1;
            if (semicolon >= 0)
            {
                finalRecipient = finalRecipient![(semicolon + 1)..].Trim();
            }

            return new BounceReport(
                finalRecipient,
                Field("Action")?.ToLowerInvariant(),
                Field("Status"),
                Field("Diagnostic-Code"),
                originalId);
        }
        catch (Exception error) when (error is FormatException or ParseException or IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static List<ReplyTokenClaim> FindReplyTokens(MimeMessage message)
    {
        var claims = new List<ReplyTokenClaim>();
        var mailboxes = SafeList(() => message.To.Mailboxes.Concat(message.Cc.Mailboxes).ToList()).ToList();

        // Mailbox providers often keep the original recipient in these when To is a list or a BCC.
        foreach (var name in new[] { "Delivered-To", "X-Original-To", "Envelope-To" })
        {
            foreach (var header in message.Headers.Where(h => h.Field.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                if (MailboxAddress.TryParse(header.Value.Trim(), out var mailbox))
                {
                    mailboxes.Add(mailbox);
                }
            }
        }

        foreach (var mailbox in mailboxes)
        {
            var address = mailbox.Address;
            var at = address.LastIndexOf('@');
            if (at <= 0)
            {
                continue;
            }

            var match = PlusTokenPattern().Match(address[..at]);
            if (match.Success && int.TryParse(match.Groups["id"].ValueSpan, out var ticketId) && ticketId > 0)
            {
                var claim = new ReplyTokenClaim(ticketId, match.Groups["token"].Value.ToLowerInvariant(), address[(at + 1)..].ToLowerInvariant());
                if (!claims.Contains(claim))
                {
                    claims.Add(claim);
                }
            }
        }

        return claims;
    }

    private static List<InboundAddress> CleanAddresses(InternetAddressList list, ref InboundProblems problems, ref bool injected)
    {
        var addresses = new List<InboundAddress>();
        IEnumerable<MailboxAddress> mailboxes;
        try
        {
            mailboxes = list.Mailboxes.ToList();
        }
        catch (Exception error) when (error is FormatException or ParseException or InvalidOperationException)
        {
            problems |= InboundProblems.InvalidAddress;
            return addresses;
        }

        foreach (var mailbox in mailboxes)
        {
            var address = mailbox.Address?.Trim() ?? "";
            if (!IsUsableAddress(address))
            {
                problems |= InboundProblems.InvalidAddress;
                continue;
            }

            var name = InboundText.CleanHeaderText(mailbox.Name, DisplayNameMaxLength, out var nameInjected);
            injected |= nameInjected;
            addresses.Add(new InboundAddress(address, name.Length > 0 ? name : null));
        }

        return addresses;
    }

    /// <summary>One local part, one @, a dotted domain, and nothing that could break out of a header.</summary>
    private static bool IsUsableAddress(string address)
    {
        var at = address.IndexOf('@');
        if (address.Length is <= 2 or > AddressMaxLength || at <= 0 || at != address.LastIndexOf('@'))
        {
            return false;
        }

        var domain = address[(at + 1)..];
        return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.')
            && !address.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>' or ',' or ';' or '"' or '(' or ')');
    }

    private static string? CleanMessageId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim().Trim('<', '>');
        return trimmed.Length is > 0 and <= MessageIdMaxLength && !trimmed.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>')
            ? trimmed
            : null;
    }

    private static List<string> ReferencedInOrder(string? inReplyTo, List<string> references)
    {
        var ordered = new List<string>();
        if (inReplyTo is not null)
        {
            ordered.Add(inReplyTo);
        }

        for (var i = references.Count - 1; i >= 0; i--)
        {
            if (!ordered.Contains(references[i], StringComparer.Ordinal))
            {
                ordered.Add(references[i]);
            }
        }

        return ordered;
    }

    private static bool IsHeaderTooLong(Exception error) =>
        error is FormatException or ParseException && error.Message.Contains("header", StringComparison.OrdinalIgnoreCase)
            && error.Message.Contains("length", StringComparison.OrdinalIgnoreCase);

    private static string? SafeHeader(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is FormatException or ParseException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static T? SafeEntity<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is FormatException or ParseException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IReadOnlyList<T> SafeList<T>(Func<IEnumerable<T>> read)
    {
        try
        {
            return read().ToList();
        }
        catch (Exception error) when (error is FormatException or ParseException or InvalidOperationException)
        {
            return [];
        }
    }

    [GeneratedRegex(@"^(re|fw|fwd|aw|wg|sv|vs|antw|tr|rv|enc)\s*(\[\d+\])?\s*[:：]\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReplyPrefixPattern();

    [GeneratedRegex(@"^(fw|fwd|wg|tr|rv|enc)\s*(\[\d+\])?\s*[:：]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForwardPrefixPattern();

    [GeneratedRegex(@"\[TL-(?<id>\d{1,9})\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SubjectTagPattern();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultipleSpacesPattern();

    [GeneratedRegex(@"^-{3,}\s*(forwarded message|begin forwarded message|weitergeleitete nachricht|message transféré|mensaje reenviado)\s*-{3,}$|^begin forwarded message\s*:$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ForwardedBlockPattern();

    [GeneratedRegex(@"^(automatic reply|auto[- ]?reply|autoreply|auto[- ]?response|out of (the )?office|abwesenheitsnotiz|automatische antwort|réponse automatique|respuesta automática|risposta automatica|ateb awtomatig)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AutoReplySubjectPattern();

    [GeneratedRegex(@"^[^+]{1,64}\+tl(?<id>\d{1,9})\.(?<token>[A-Za-z2-7]{10})$", RegexOptions.CultureInvariant)]
    private static partial Regex PlusTokenPattern();

    [GeneratedRegex(@"[<>:""|?*\x00-\x1F]")]
    private static partial Regex FileNameReservedPattern();

    /// <summary>Thrown by <see cref="LimitedReadStream"/> once more than the allowed bytes have been read.</summary>
    private sealed class RawMessageTooLargeException : Exception;

    /// <summary>Reads through to another stream, but stops with an error past a byte limit (for streams that can't report their length).</summary>
    private sealed class LimitedReadStream(Stream inner, long limit) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            _read += read;
            return _read > limit ? throw new RawMessageTooLargeException() : read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        // The caller owns the inner stream.
        protected override void Dispose(bool disposing) { }
    }

    /// <summary>Counts bytes written and keeps none of them.</summary>
    private sealed class CountingStream : Stream
    {
        private long _length;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => _length += count;
        public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
