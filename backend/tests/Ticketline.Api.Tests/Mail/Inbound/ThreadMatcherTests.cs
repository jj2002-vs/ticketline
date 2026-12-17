using System.Text;
using Ticketline.Api.Mail.Inbound;
using static Ticketline.Api.Tests.Mail.Inbound.InboundFixtures;

namespace Ticketline.Api.Tests.Mail.Inbound;

public sealed class ThreadMatcherTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("a test key that is long enough for HMAC");

    private static string? TokenFor(int ticketId) => ticketId is > 0 and < 5000 ? ReplyToken.Compute(Key, ticketId) : null;

    private static ParsedInboundEmail Email(
        string? inReplyTo = null, string[]? references = null, ReplyTokenClaim[]? tokens = null, int? tag = null) =>
        new()
        {
            InReplyTo = inReplyTo,
            References = references ?? [],
            ReferencedMessageIds = [.. new[] { inReplyTo }.OfType<string>(), .. (references ?? []).Reverse()],
            ReplyTokens = tokens ?? [],
            SubjectTicketTag = tag,
        };

    [Fact]
    public void Our_own_message_id_in_In_Reply_To_names_the_ticket()
    {
        var candidates = ThreadMatcher.FindCandidates(Email(inReplyTo: "tl.1013.42.a1b2c3d4e5f6@helpdesk.example"), OurDomain, TokenFor);

        Assert.Equal([new ThreadCandidate(1013, ThreadMatchReason.MessageReference, NeedsSenderCheck: false)], candidates);
    }

    [Fact]
    public void Candidates_come_in_order_strongest_first_without_duplicates()
    {
        var email = Email(
            inReplyTo: "tl.20.5.aaaaaaaaaaaa@helpdesk.example",
            references: ["tl.10.1.bbbbbbbbbbbb@helpdesk.example", "tl.20.5.aaaaaaaaaaaa@helpdesk.example"],
            tokens: [new ReplyTokenClaim(30, TokenFor(30)!, OurDomain)],
            tag: 20);

        var candidates = ThreadMatcher.FindCandidates(email, OurDomain, TokenFor);

        Assert.Equal(
            [
                new ThreadCandidate(20, ThreadMatchReason.MessageReference, false),
                new ThreadCandidate(10, ThreadMatchReason.MessageReference, false),
                new ThreadCandidate(30, ThreadMatchReason.ReplyToken, false),
                new ThreadCandidate(20, ThreadMatchReason.SubjectTag, true),
            ],
            candidates);
    }

    [Theory]
    [InlineData("tl.1013.42.a1b2c3d4e5f6@other.example")] // someone else's domain
    [InlineData("tl.0.42.a1b2c3d4e5f6@helpdesk.example")] // our email that wasn't about a ticket
    [InlineData("CAF9xQ1mZp8Lk2s@mail.gmail.com")]
    [InlineData("tl.abc.42.a1b2c3d4e5f6@helpdesk.example")]
    [InlineData("tl.1013.42.nothex!@helpdesk.example")]
    public void Other_message_ids_name_no_ticket(string messageId)
    {
        Assert.Null(ThreadMatcher.TicketIdFromOurMessageId(messageId, OurDomain));
    }

    [Fact]
    public void Message_ids_with_angle_brackets_or_different_case_still_match()
    {
        Assert.Equal(7, ThreadMatcher.TicketIdFromOurMessageId("<TL.7.1.ABCDEF123456@HelpDesk.Example>", OurDomain));
    }

    [Fact]
    public void A_reply_token_counts_only_when_it_matches_the_tickets_token()
    {
        var good = new ReplyTokenClaim(1013, TokenFor(1013)!, OurDomain);
        var wrongTicket = new ReplyTokenClaim(1014, TokenFor(1013)!, OurDomain);
        var guessed = new ReplyTokenClaim(1015, "aaaaaaaaaa", OurDomain);
        var otherDomain = new ReplyTokenClaim(1016, TokenFor(1016)!, "other.example");
        var noSuchTicket = new ReplyTokenClaim(9999, "aaaaaaaaaa", OurDomain);

        var candidates = ThreadMatcher.FindCandidates(Email(tokens: [good, wrongTicket, guessed, otherDomain, noSuchTicket]), OurDomain, TokenFor);

        Assert.Equal([new ThreadCandidate(1013, ThreadMatchReason.ReplyToken, false)], candidates);
    }

    [Fact]
    public void A_subject_tag_alone_needs_the_sender_checked()
    {
        var candidate = Assert.Single(ThreadMatcher.FindCandidates(Email(tag: 55), OurDomain, TokenFor));

        Assert.Equal(new ThreadCandidate(55, ThreadMatchReason.SubjectTag, NeedsSenderCheck: true), candidate);
    }

    [Fact]
    public void The_Gmail_sample_matches_by_message_id_then_token_then_tag()
    {
        var email = Parse("gmail-reply.eml");
        string? Expected(int id) => id == 1013 ? "abcdefgh23" : null;

        var candidates = ThreadMatcher.FindCandidates(email, OurDomain, Expected);

        Assert.Equal(
            [ThreadMatchReason.MessageReference, ThreadMatchReason.ReplyToken, ThreadMatchReason.SubjectTag],
            candidates.Select(c => c.Reason));
        Assert.All(candidates, c => Assert.Equal(1013, c.TicketId));
    }

    [Fact]
    public void Reply_tokens_are_ten_base32_characters_and_differ_by_ticket_and_key()
    {
        var token = ReplyToken.Compute(Key, 1013);

        Assert.True(ReplyToken.IsWellFormed(token));
        Assert.Equal(token, ReplyToken.Compute(Key, 1013));
        Assert.NotEqual(token, ReplyToken.Compute(Key, 1014));
        Assert.NotEqual(token, ReplyToken.Compute(Encoding.UTF8.GetBytes("a different key entirely"), 1013));
    }

    [Theory]
    [InlineData("abcdefgh23", true)]
    [InlineData("ABCDEFGH23", false)] // the parser lowercases before checking
    [InlineData("abcdefgh01", false)] // 0 and 1 aren't base32
    [InlineData("abcdefgh2", false)]
    [InlineData("abcdefgh234", false)]
    [InlineData(null, false)]
    public void Token_format_is_checked(string? token, bool expected)
    {
        Assert.Equal(expected, ReplyToken.IsWellFormed(token));
    }

    [Fact]
    public void Fixed_time_comparison_matches_only_equal_tokens()
    {
        Assert.True(ReplyToken.FixedTimeEquals("abcdefgh23", "abcdefgh23"));
        Assert.False(ReplyToken.FixedTimeEquals("abcdefgh23", "abcdefgh24"));
        Assert.False(ReplyToken.FixedTimeEquals("abcdefgh23", null));
        Assert.False(ReplyToken.FixedTimeEquals(null, null));
    }
}
