using Ticketline.Api.Mail.Inbound;

namespace Ticketline.Api.Tests.Mail.Inbound;

public sealed class ReplyTextExtractorTests
{
    private const string Marker = ReplyTextExtractor.ReplyMarker;

    [Fact]
    public void Our_marker_cuts_everything_below_it()
    {
        var (reply, cut) = ReplyTextExtractor.Extract($"Yes, please go ahead.\n\n{Marker}\n\nTom Reid replied: shall I reset it?");

        Assert.Equal("Yes, please go ahead.", reply);
        Assert.Equal(ReplyCut.Marker, cut);
    }

    [Fact]
    public void A_quoted_marker_takes_its_quote_and_wrote_line_with_it()
    {
        var text = $"Done, thanks.\n\nOn Thu, 17 Dec 2026, Ticketline Support wrote:\n> {Marker}\n> Tom replied.";

        var (reply, _) = ReplyTextExtractor.Extract(text);

        Assert.Equal("Done, thanks.", reply);
    }

    [Theory]
    [InlineData("On Thu, 17 Dec 2026 at 10:15, Ticketline Support <support@helpdesk.example> wrote:")]
    [InlineData("On 17 Dec 2026, at 10:15, Tom Reid <tom@contoso.example> wrote:")]
    [InlineData("Am 17.12.2026 um 10:15 schrieb Ticketline Support <support@helpdesk.example>:")]
    [InlineData("Le jeu. 17 déc. 2026 à 10:15, Ticketline Support <support@helpdesk.example> a écrit :")]
    [InlineData("El jue, 17 dic 2026 a las 10:15, Ticketline Support (<support@helpdesk.example>) escribió:")]
    [InlineData("Ar Iau, 17 Rhag 2026 am 10:15 ysgrifennodd Ticketline Support <support@helpdesk.example>:")]
    [InlineData("Op do 17 dec. 2026 om 10:15 schreef Ticketline Support <support@helpdesk.example>:")]
    [InlineData("Il giorno gio 17 dic 2026 alle ore 10:15 Ticketline Support ha scritto:")]
    public void Wrote_lines_in_several_languages_start_the_quote(string wroteLine)
    {
        var (reply, cut) = ReplyTextExtractor.Extract($"The new text.\n\n{wroteLine}\n\n> the old text\n> more old text");

        Assert.Equal("The new text.", reply);
        Assert.True(cut.HasFlag(ReplyCut.WroteLine));
    }

    [Fact]
    public void A_wrote_line_wrapped_over_two_lines_is_still_found()
    {
        var text = "Fixed now.\n\nOn Thu, 17 Dec 2026 at 10:15, Ticketline Support <\nsupport@helpdesk.example> wrote:\n\n> old";

        var (reply, cut) = ReplyTextExtractor.Extract(text);

        Assert.Equal("Fixed now.", reply);
        Assert.True(cut.HasFlag(ReplyCut.WroteLine));
    }

    [Theory]
    [InlineData("-----Original Message-----")]
    [InlineData("-----Ursprüngliche Nachricht-----")]
    [InlineData("-----Message d'origine-----")]
    [InlineData("-----Mensaje original-----")]
    public void Original_message_separators_start_the_quote(string separator)
    {
        var (reply, cut) = ReplyTextExtractor.Extract($"Still broken.\n\n{separator}\nFrom: Ticketline\nSent: today\n\nold");

        Assert.Equal("Still broken.", reply);
        Assert.Equal(ReplyCut.OriginalMessage, cut);
    }

    [Fact]
    public void An_Outlook_header_block_starts_the_quote()
    {
        var text = "Thanks.\n\nFrom: Ticketline Support <support@helpdesk.example>\nSent: 17 December 2026 10:15\nTo: Priya Shah\nSubject: [TL-1] Printer\n\nold";

        var (reply, cut) = ReplyTextExtractor.Extract(text);

        Assert.Equal("Thanks.", reply);
        Assert.Equal(ReplyCut.OutlookHeaders, cut);
    }

    [Fact]
    public void A_lone_From_line_in_the_reply_is_not_a_header_block()
    {
        var text = "From: my point of view, the printer is fine.\nCould you check the toner?";

        var (reply, cut) = ReplyTextExtractor.Extract(text);

        Assert.Equal(text, reply);
        Assert.Equal(ReplyCut.None, cut);
    }

    [Fact]
    public void Trailing_quoted_lines_are_cut_but_quotes_in_the_middle_are_kept()
    {
        var text = "> Did you restart it?\nYes, twice.\n\n> old line one\n>\n> old line two\n";

        var (reply, cut) = ReplyTextExtractor.Extract(text);

        Assert.Equal("> Did you restart it?\nYes, twice.", reply);
        Assert.Equal(ReplyCut.QuotedBlock, cut);
    }

    [Fact]
    public void The_signature_after_dash_dash_space_is_cut()
    {
        var (reply, cut) = ReplyTextExtractor.Extract("All good now.\n\n-- \nGrace Wilson\next. 4412");

        Assert.Equal("All good now.", reply);
        Assert.Equal(ReplyCut.Signature, cut);
    }

    [Theory]
    [InlineData("Sent from my iPhone")]
    [InlineData("Sent from Outlook for Android")]
    [InlineData("Get Outlook for iOS")]
    [InlineData("Von meinem iPhone gesendet")]
    public void A_sent_from_my_phone_line_at_the_end_is_cut(string line)
    {
        var (reply, _) = ReplyTextExtractor.Extract($"Thanks!\n\n{line}");

        Assert.Equal("Thanks!", reply);
    }

    [Fact]
    public void Text_that_is_all_quote_falls_back_to_the_full_text()
    {
        var text = "> just a quote\n> nothing new";

        var (reply, cut) = ReplyTextExtractor.Extract(text);

        Assert.Equal(text, reply);
        Assert.True(cut.HasFlag(ReplyCut.FellBackToFullText));
    }

    [Fact]
    public void A_reply_starting_with_the_marker_falls_back_to_the_full_text()
    {
        var (reply, cut) = ReplyTextExtractor.Extract($"{Marker}\nTom replied: anything else?");

        Assert.Equal($"{Marker}\nTom replied: anything else?", reply);
        Assert.True(cut.HasFlag(ReplyCut.FellBackToFullText));
    }

    [Fact]
    public void Empty_text_stays_empty()
    {
        Assert.Equal(("", ReplyCut.None), ReplyTextExtractor.Extract("  \r\n \n"));
    }

    [Fact]
    public void Whitespace_is_normalised()
    {
        var (reply, _) = ReplyTextExtractor.Extract("Line one   \r\n\r\n\r\n\r\nLine two\r\n");

        Assert.Equal("Line one\n\nLine two", reply);
    }

    [Fact]
    public void A_forward_keeps_its_quoted_content_but_still_drops_the_signature()
    {
        var text = "Please look at this.\n\n-----Original Message-----\nFrom: someone\nSent: today\nTo: me\n\nThe thing\n\n-- \nPriya";

        var (reply, cut) = ReplyTextExtractor.Extract(text, isForward: true);

        Assert.StartsWith("Please look at this.", reply);
        Assert.Contains("The thing", reply);
        Assert.DoesNotContain("Priya", reply);
        Assert.Equal(ReplyCut.Signature, cut);
    }
}
