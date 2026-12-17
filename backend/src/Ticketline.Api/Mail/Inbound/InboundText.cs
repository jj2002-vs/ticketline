using System.Text;

namespace Ticketline.Api.Mail.Inbound;

/// <summary>Cleaning for text that arrives by email.</summary>
public static class InboundText
{
    /// <summary>Added where text was cut at <see cref="InboundLimits.MaxBodyCharacters"/>.</summary>
    public const string ShortenedNote = "(message shortened)";

    /// <summary>
    /// Message text made safe and tidy: Unicode in composed form (NFC), LF line endings, no control characters
    /// other than tab and newline, no zero-width or bidirectional-override characters, no trailing spaces, at most one
    /// blank line in a row, and no blank lines at either end.
    /// </summary>
    public static string NormaliseBody(string text)
    {
        if (text.Length == 0)
        {
            return "";
        }

        var composed = SafeNormalise(RemoveLoneSurrogates(text.Replace("\r\n", "\n").Replace('\r', '\n')));
        var kept = new StringBuilder(composed.Length);
        foreach (var c in composed)
        {
            if (c is '\n' or '\t' || (!char.IsControl(c) && !IsInvisibleFormatting(c)))
            {
                kept.Append(c == '\u00A0' ? ' ' : c);
            }
        }

        var output = new StringBuilder(kept.Length);
        var blankRun = 0;
        foreach (var rawLine in kept.ToString().Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.Length == 0)
            {
                blankRun++;
                continue;
            }

            if (output.Length > 0)
            {
                output.Append(blankRun > 0 ? "\n\n" : "\n");
            }

            output.Append(line);
            blankRun = 0;
        }

        return output.ToString();
    }

    /// <summary>
    /// A header value (subject, display name) as one line with no control characters, so it can never add headers
    /// if it's echoed into an outgoing email. <paramref name="injected"/> is set when line breaks or control
    /// characters had to be removed.
    /// </summary>
    public static string CleanHeaderText(string? value, int maxLength, out bool injected)
    {
        injected = false;
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        var composed = SafeNormalise(RemoveLoneSurrogates(value));
        var output = new StringBuilder(Math.Min(composed.Length, maxLength + 1));
        var lastWasSpace = true;
        foreach (var c in composed)
        {
            if (c is '\r' or '\n' || char.IsControl(c) && c != '\t')
            {
                injected = true;
                AppendSpace();
                continue;
            }

            if (IsInvisibleFormatting(c))
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                AppendSpace();
                continue;
            }

            output.Append(c);
            lastWasSpace = false;
        }

        var clean = output.ToString().Trim();
        return clean.Length <= maxLength ? clean : clean[..(maxLength - 1)].TrimEnd() + "…";

        void AppendSpace()
        {
            if (!lastWasSpace)
            {
                output.Append(' ');
                lastWasSpace = true;
            }
        }
    }

    /// <summary>Cuts <paramref name="text"/> to <paramref name="maxCharacters"/> with a note, without splitting a surrogate pair.</summary>
    public static string Truncate(string text, int maxCharacters, out bool truncated)
    {
        truncated = text.Length > maxCharacters;
        if (!truncated)
        {
            return text;
        }

        var reserve = ShortenedNote.Length + 2;
        var cut = Math.Max(0, maxCharacters - reserve);
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd() + "\n\n" + ShortenedNote;
    }

    /// <summary>Zero-width and bidirectional control characters: invisible, and used to disguise text.</summary>
    private static bool IsInvisibleFormatting(char c) =>
        c is >= '\u200B' and <= '\u200F'
            or >= '\u202A' and <= '\u202E'
            or >= '\u2060' and <= '\u2064'
            or >= '\u2066' and <= '\u2069'
            or '\uFEFF' or '\u00AD';

    /// <summary>Drops halves of surrogate pairs that have no partner: invalid UTF-16 that the database can't store.</summary>
    private static string RemoveLoneSurrogates(string value)
    {
        StringBuilder? output = null;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var paired = char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]);
            if (paired)
            {
                output?.Append(c).Append(value[i + 1]);
                i++;
                continue;
            }

            if (char.IsSurrogate(c))
            {
                output ??= new StringBuilder(value, 0, i, value.Length);
                continue;
            }

            output?.Append(c);
        }

        return output?.ToString() ?? value;
    }

    /// <summary>NFC, falling back to the text as it is if it can't be normalised.</summary>
    private static string SafeNormalise(string value)
    {
        try
        {
            return value.IsNormalized(NormalizationForm.FormC) ? value : value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return value;
        }
    }
}
