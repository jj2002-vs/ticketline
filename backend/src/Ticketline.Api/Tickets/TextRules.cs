namespace Ticketline.Api.Tickets;

/// <summary>Rules shared by every piece of free text people type into tickets and comments.</summary>
public static class TextRules
{
    public const string ControlCharactersMessage = "Remove unsupported characters (control codes) from this text.";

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
