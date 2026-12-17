namespace Ticketline.Api.Tickets;

/// <summary>Rules shared by every piece of free text people type: tickets, comments and team names.</summary>
public static class TextRules
{
    public const string RequiredMessage = "This is required.";

    public const string ControlCharactersMessage = "Remove unsupported characters (control codes) from this text.";

    /// <summary>
    /// What's wrong with a piece of text someone typed, or null if nothing is: control characters, or more than
    /// <paramref name="maxLength"/> characters once trimmed. Blank text is left to the caller, which knows whether
    /// the field is required and how to say so.
    /// </summary>
    public static string? Problem(string value, int maxLength)
    {
        if (HasControlCharacters(value))
        {
            return ControlCharactersMessage;
        }

        return value.Trim().Length > maxLength ? $"Keep this to {maxLength} characters or fewer." : null;
    }

    /// <summary>
    /// True when the text holds control characters other than tab and line breaks.
    /// PostgreSQL can't store NUL at all, and the rest never come from someone typing.
    /// </summary>
    public static bool HasControlCharacters(string value)
    {
        foreach (var c in value)
        {
            if (char.IsControl(c) && c is not ('\t' or '\r' or '\n'))
            {
                return true;
            }
        }
        return false;
    }
}
