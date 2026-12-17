using System.Text;
using Ticketline.Api.Mail.Inbound;
using static Ticketline.Api.Tests.Mail.Inbound.InboundFixtures;

namespace Ticketline.Api.Tests.Mail.Inbound;

/// <summary>Hostile and broken input: every case comes back as a result with a reason, never an exception.</summary>
public sealed class InboundSafetyTests
{
    private const string Headers = "From: someone@contoso.example\r\nTo: support@helpdesk.example\r\nSubject: Test\r\nMIME-Version: 1.0\r\n";

    [Fact]
    public void A_message_over_the_size_limit_is_refused_before_parsing()
    {
        var raw = Headers + "\r\n" + new string('x', 50_000);

        var email = ParseText(raw, InboundLimits.Default with { MaxRawBytes = 10_000 });

        Assert.Equal(InboundProblems.TooLarge, email.Problems);
        Assert.False(email.IsUsable);
    }

    [Fact]
    public void A_stream_that_cannot_report_its_length_is_still_cut_off_at_the_limit()
    {
        var raw = Encoding.UTF8.GetBytes(Headers + "\r\n" + new string('x', 50_000));
        using var stream = new NonSeekableStream(new MemoryStream(raw));

        var email = InboundEmailParser.ParseRaw(stream, InboundLimits.Default with { MaxRawBytes = 10_000 });

        Assert.Equal(InboundProblems.TooLarge, email.Problems);
    }

    [Fact]
    public void Deeply_nested_multiparts_are_refused()
    {
        var raw = new StringBuilder(Headers);
        const int levels = 60;
        for (var i = 0; i < levels; i++)
        {
            raw.Append($"Content-Type: multipart/mixed; boundary=\"b{i}\"\r\n\r\n--b{i}\r\n");
        }

        raw.Append("Content-Type: text/plain\r\n\r\nbottom\r\n");
        for (var i = levels - 1; i >= 0; i--)
        {
            raw.Append($"--b{i}--\r\n");
        }

        var email = ParseText(raw.ToString());

        Assert.True(email.Problems.HasFlag(InboundProblems.TooDeep));
        Assert.False(email.IsUsable);
        Assert.Equal("", email.Text); // the body isn't processed
    }

    [Fact]
    public void A_message_with_too_many_parts_is_refused()
    {
        var raw = new StringBuilder(Headers).Append("Content-Type: multipart/mixed; boundary=\"many\"\r\n\r\n");
        for (var i = 0; i < 300; i++)
        {
            raw.Append($"--many\r\nContent-Type: text/plain\r\n\r\npart {i}\r\n");
        }

        raw.Append("--many--\r\n");

        var email = ParseText(raw.ToString());

        Assert.True(email.Problems.HasFlag(InboundProblems.TooManyParts));
        Assert.False(email.IsUsable);
        Assert.Empty(email.Attachments);
    }

    [Fact]
    public void A_message_with_too_many_headers_is_refused()
    {
        var raw = new StringBuilder(Headers);
        for (var i = 0; i < 600; i++)
        {
            raw.Append($"X-Filler-{i}: value\r\n");
        }

        raw.Append("\r\nBody\r\n");

        var email = ParseText(raw.ToString());

        Assert.True(email.Problems.HasFlag(InboundProblems.TooManyHeaders));
        Assert.False(email.IsUsable);
    }

    [Fact]
    public void A_single_enormous_header_is_refused()
    {
        var raw = Headers + "X-Huge: " + string.Join("\r\n ", Enumerable.Repeat(new string('y', 70), 1000)) + "\r\n\r\nBody\r\n";

        var email = ParseText(raw);

        Assert.True(email.Problems.HasFlag(InboundProblems.HeaderTooLong));
        Assert.False(email.IsUsable);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\r\n\r\n")]
    [InlineData("this is not an email at all")]
    [InlineData("From: \r\n\r\n")]
    [InlineData("From: <<<>>>@@@\r\nSubject: \u0000\r\n\r\n\u0000\u0001")]
    public void Garbage_input_comes_back_unusable_without_throwing(string raw)
    {
        var email = ParseText(raw);

        Assert.False(email.IsUsable);
    }

    [Fact]
    public void Random_bytes_come_back_unusable_without_throwing()
    {
        var random = new Random(20261217);
        for (var i = 0; i < 50; i++)
        {
            var bytes = new byte[random.Next(1, 4000)];
            random.NextBytes(bytes);
            using var stream = new MemoryStream(bytes);

            var email = InboundEmailParser.ParseRaw(stream);

            Assert.NotNull(email);
        }
    }

    [Fact]
    public void A_multipart_whose_boundary_never_closes_is_still_read()
    {
        var raw = Headers + "Content-Type: multipart/alternative; boundary=\"open\"\r\n\r\n--open\r\nContent-Type: text/plain\r\n\r\nStill readable\r\n";

        var email = ParseText(raw);

        Assert.True(email.IsUsable);
        Assert.Equal("Still readable", email.Text);
    }

    [Fact]
    public void Broken_base64_and_an_unknown_charset_still_give_a_result()
    {
        var raw = Headers + "Content-Type: text/plain; charset=x-made-up-charset\r\nContent-Transfer-Encoding: base64\r\n\r\n!!!not base64!!!\r\n";

        var email = ParseText(raw);

        Assert.True(email.IsUsable);
        Assert.NotNull(email.Text);
    }

    [Fact]
    public void Invalid_addresses_are_dropped_and_reported()
    {
        var email = ParseText("From: someone@contoso.example\r\nTo: support@helpdesk.example, \"bad\" <no-at-sign>, x@y@z, local@machine\r\nSubject: hi\r\n\r\nBody\r\n");

        Assert.True(email.Problems.HasFlag(InboundProblems.InvalidAddress));
        Assert.Equal(["support@helpdesk.example"], email.To.Select(a => a.Address));
    }

    [Fact]
    public void Message_ids_that_are_far_too_long_are_ignored()
    {
        var huge = new string('a', 600) + "@contoso.example";
        var email = ParseText($"From: someone@contoso.example\r\nMessage-ID: <{huge}>\r\nIn-Reply-To: <ok@contoso.example>\r\nSubject: hi\r\n\r\nBody\r\n");

        Assert.Null(email.MessageId);
        Assert.Equal("ok@contoso.example", email.InReplyTo);
    }

    [Fact]
    public void Huge_html_is_cut_before_it_is_parsed()
    {
        var html = "<p>" + string.Concat(Enumerable.Repeat("word ", 20_000)) + "</p>";
        var email = ParseText(Headers + "Content-Type: text/html\r\n\r\n" + html, InboundLimits.Default with { MaxHtmlCharacters = 5_000 });

        Assert.True(email.IsUsable);
        Assert.True(email.Problems.HasFlag(InboundProblems.BodyTruncated));
        Assert.True(email.Text.Length < 5_000);
    }

    [Fact]
    public void Header_text_cleaning_removes_line_breaks_and_caps_length()
    {
        var clean = InboundText.CleanHeaderText("Line one\r\nBcc: x@y\u0000 end", 15, out var injected);

        Assert.True(injected);
        Assert.Equal("Line one Bcc:…", clean);
    }

    [Fact]
    public void Lone_surrogates_are_removed_from_text()
    {
        Assert.Equal("ab", InboundText.NormaliseBody("a\uD800b"));
        Assert.Equal("a😀b", InboundText.NormaliseBody("a😀b"));
    }

    [Fact]
    public void Text_is_composed_to_NFC()
    {
        Assert.Equal("caf\u00E9", InboundText.NormaliseBody("cafe\u0301"));
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
