using Ticketline.Api.Mail.Inbound;
using static Ticketline.Api.Tests.Mail.Inbound.InboundFixtures;

namespace Ticketline.Api.Tests.Mail.Inbound;

public sealed class InboundEmailParserTests
{
    [Fact]
    public void A_Gmail_reply_keeps_only_the_new_text_and_its_threading_headers()
    {
        var email = Parse("gmail-reply.eml");

        Assert.True(email.IsUsable);
        Assert.Equal(InboundProblems.None, email.Problems);
        Assert.Equal(new InboundAddress("priya.shah@contoso.example", "Priya Shah"), email.From);
        Assert.Equal("Re: [TL-1013] Payroll system won't load for anyone in Finance", email.Subject);
        Assert.Equal("Payroll system won't load for anyone in Finance", email.NormalisedSubject);
        Assert.Equal(1013, email.SubjectTicketTag);
        Assert.Equal("CAF9xQ1mZp8Lk2s@mail.gmail.com", email.MessageId);
        Assert.Equal("tl.1013.42.a1b2c3d4e5f6@helpdesk.example", email.InReplyTo);
        Assert.Equal(["CAF0first@mail.gmail.com", "tl.1013.42.a1b2c3d4e5f6@helpdesk.example"], email.References);
        Assert.Equal(["tl.1013.42.a1b2c3d4e5f6@helpdesk.example", "CAF0first@mail.gmail.com"], email.ReferencedMessageIds);
        Assert.Equal([new ReplyTokenClaim(1013, "abcdefgh23", OurDomain)], email.ReplyTokens);

        Assert.Equal("Thanks Tom, that's sorted it. Payroll loads again for everyone on floor 3.\n\nPriya", email.ReplyText);
        Assert.True(email.ReplyCut.HasFlag(ReplyCut.WroteLine));
        Assert.Contains("Could you try clearing the browser cache", email.Text);
        Assert.False(email.IsAutoReply);
        Assert.Empty(email.Attachments);
    }

    [Fact]
    public void An_Outlook_desktop_reply_is_cut_at_the_original_message_line()
    {
        var email = Parse("outlook-desktop-reply.eml");

        Assert.Equal("[TL-1012] VPN drops every few minutes", email.Subject[4..]);
        Assert.Equal("VPN drops every few minutes", email.NormalisedSubject);
        Assert.Equal(new InboundAddress("daniel.okafor@contoso.example", "Okafor, Daniel"), email.From);
        Assert.Equal(
            "Hi Alex,\n\nIt dropped again at 10:58. I've attached nothing this time, just letting you know.\n\nKind regards,\nDaniel Okafor\nInfrastructure Planning",
            email.ReplyText);
        Assert.Equal(ReplyCut.OriginalMessage, email.ReplyCut);
    }

    [Fact]
    public void An_Outlook_on_the_web_reply_in_HTML_only_is_cut_where_the_quoted_message_starts()
    {
        var email = Parse("outlook-web-reply.eml");

        Assert.Equal("I swapped the label roll as you suggested and it's printing properly now.\nThanks, Mei", email.ReplyText);
        Assert.True(email.ReplyCut.HasFlag(ReplyCut.HtmlQuote));
        Assert.Contains("From: Ticketline Support", email.Text);
        Assert.DoesNotContain("<div", email.Text);
        Assert.DoesNotContain("</", email.Text);
        Assert.DoesNotContain("margin", email.Text); // the <style> block
    }

    [Fact]
    public void An_Outlook_header_block_and_the_rule_above_it_are_cut()
    {
        var email = Parse("outlook-headers-reply.eml");

        Assert.Equal("Still jamming after the reset, I'm afraid.", email.ReplyText);
        Assert.Equal(ReplyCut.OutlookHeaders, email.ReplyCut);
    }

    [Fact]
    public void An_Apple_Mail_reply_drops_the_quote_and_the_sent_from_line()
    {
        var email = Parse("apple-mail-reply.eml");

        Assert.Equal("The new charger works, thank you! You can close this one.", email.ReplyText);
        Assert.True(email.ReplyCut.HasFlag(ReplyCut.Signature));
        Assert.Equal([new ReplyTokenClaim(1010, "qrstuvwx45", OurDomain)], email.ReplyTokens);
        Assert.Equal("9F3A1B2C-4D5E-6F70-8192-A3B4C5D6E7F8@contoso.example", email.MessageId);
    }

    [Fact]
    public void A_Thunderbird_reply_drops_the_signature_and_the_quote_below_it()
    {
        var email = Parse("thunderbird-reply.eml");

        Assert.Equal("Updating the audio driver fixed it. Sound works in Teams now.", email.ReplyText);
        Assert.True(email.ReplyCut.HasFlag(ReplyCut.Signature));
    }

    [Fact]
    public void A_German_reply_is_cut_at_its_schrieb_line()
    {
        var email = Parse("german-reply.eml");

        Assert.Equal("Danke, der Drucker funktioniert wieder.", email.ReplyText);
        Assert.Equal("Drucker im 3. Stock", email.NormalisedSubject);
        Assert.Equal(1020, email.SubjectTicketTag);
    }

    [Fact]
    public void HTML_only_mail_becomes_readable_text_with_links_lists_and_no_hidden_or_script_content()
    {
        var email = Parse("html-only.eml");

        Assert.Equal(
            """
            Hello IT,

            Could hot desk 14 get a second monitor? The details:

            - Desk: 14, floor 2
            - Model we use: standard 27" (https://intranet.contoso.example/kit/monitors)

            Our policy is on https://intranet.contoso.example/policy.

            Cost code FIN-204

            Thanks,
            Ruth
            """.ReplaceLineEndings("\n"),
            email.Text);
        Assert.Equal(email.Text, email.ReplyText);
        Assert.DoesNotContain("alert", email.Text);
        Assert.DoesNotContain("hidden preheader", email.Text);
        Assert.DoesNotContain("ignored", email.Text);
    }

    [Fact]
    public void A_forward_keeps_the_forwarded_message_as_the_content()
    {
        var email = Parse("forwarded.eml");

        Assert.True(email.IsForward);
        Assert.Equal("Your mailbox is almost full", email.NormalisedSubject);
        Assert.Contains("Is this one genuine?", email.ReplyText);
        Assert.Contains("Your mailbox is 98% full", email.ReplyText);
        Assert.Contains("From: Mail Administrator", email.ReplyText);
    }

    [Fact]
    public void An_out_of_office_reply_is_flagged_as_automatic()
    {
        var email = Parse("auto-reply.eml");

        Assert.True(email.IsAutoReply);
        Assert.False(email.IsBounce);
        Assert.True(email.Automation.HasFlag(InboundAutomation.AutoSubmitted));
        Assert.True(email.Automation.HasFlag(InboundAutomation.AutoReplySubject));
    }

    [Theory]
    [InlineData("X-Autoreply: yes", "Re: hello", InboundAutomation.AutoReplyHeader)]
    [InlineData("X-Autorespond: Out of office", "Re: hello", InboundAutomation.AutoReplyHeader)]
    [InlineData("Precedence: bulk", "News", InboundAutomation.BulkPrecedence)]
    [InlineData("Precedence: junk", "Offer", InboundAutomation.BulkPrecedence)]
    [InlineData("X-Mailer: Something", "Out of Office: Back on Monday", InboundAutomation.AutoReplySubject)]
    [InlineData("X-Mailer: Something", "Abwesenheitsnotiz: Jonas Becker", InboundAutomation.AutoReplySubject)]
    [InlineData("X-Mailer: Something", "Réponse automatique : absent", InboundAutomation.AutoReplySubject)]
    public void Automatic_mail_is_recognised_by_its_headers_or_subject(string header, string subject, InboundAutomation expected)
    {
        var email = ParseText($"From: someone@contoso.example\r\nTo: support@helpdesk.example\r\nSubject: {subject}\r\n{header}\r\n\r\nBody\r\n");

        Assert.Equal(expected, email.Automation);
        Assert.True(email.IsAutoReply);
    }

    [Fact]
    public void Auto_Submitted_no_is_a_person_writing()
    {
        var email = ParseText("From: someone@contoso.example\r\nTo: support@helpdesk.example\r\nSubject: Help\r\nAuto-Submitted: no\r\n\r\nBody\r\n");

        Assert.Equal(InboundAutomation.None, email.Automation);
        Assert.False(email.IsAutoReply);
    }

    [Fact]
    public void A_bounce_is_recognised_and_its_report_read()
    {
        var email = Parse("bounce.eml");

        Assert.True(email.IsBounce);
        Assert.True(email.Automation.HasFlag(InboundAutomation.Bounce));
        var report = Assert.IsType<BounceReport>(email.Bounce);
        Assert.Equal("nobody@contoso.example", report.FinalRecipient);
        Assert.Equal("failed", report.Action);
        Assert.Equal("5.1.1", report.Status);
        Assert.StartsWith("smtp; 550 5.1.1", report.Diagnostic);
        Assert.Equal("tl.1009.80.cafebabe1234@helpdesk.example", report.OriginalMessageId);
        Assert.True(report.IsPermanent);
    }

    [Fact]
    public void Mailing_list_mail_is_flagged_so_the_caller_can_apply_its_known_user_rule()
    {
        var email = Parse("mailing-list.eml");

        Assert.Equal(InboundAutomation.MailingList | InboundAutomation.BulkPrecedence, email.Automation);
        Assert.True(email.IsAutoReply);
    }

    [Fact]
    public void Line_breaks_hidden_in_encoded_headers_are_removed_and_reported()
    {
        var email = Parse("header-injection.eml");

        Assert.True(email.IsUsable);
        Assert.True(email.Problems.HasFlag(InboundProblems.HeaderInjection));
        Assert.StartsWith("Help", email.Subject);
        Assert.EndsWith("Bcc: victim@example.com", email.Subject);
        Assert.StartsWith("Priya", email.From!.DisplayName);
        Assert.EndsWith("X-Injected: yes", email.From.DisplayName);
        Assert.DoesNotContain(email.Subject + email.From.DisplayName, c => c is '\r' or '\n' || char.IsControl(c));
    }

    [Fact]
    public void Attachments_are_listed_with_safe_names_sizes_and_content_on_demand()
    {
        var email = Parse("attachments.eml");

        Assert.Equal("Logs attached, and a screenshot of the error.", email.ReplyText);
        Assert.Collection(
            email.Attachments,
            screenshot =>
            {
                Assert.Equal("screenshot.png", screenshot.FileName);
                Assert.Equal("image/png", screenshot.ContentType);
                Assert.True(screenshot.IsInline);
                Assert.Equal("shot1@contoso.example", screenshot.ContentId);
                Assert.Equal(208, screenshot.SizeBytes);
            },
            pdf =>
            {
                Assert.Equal("vpn-report.pdf", pdf.FileName);
                Assert.Equal("application/pdf", pdf.ContentType);
                Assert.False(pdf.IsInline);
                using var content = pdf.OpenContent();
                using var reader = new StreamReader(content);
                Assert.StartsWith("%PDF-1.4", reader.ReadToEnd());
                Assert.Equal(1025, pdf.SizeBytes);
            },
            traversal => Assert.Equal("passwd", traversal.FileName),
            reserved =>
            {
                Assert.Equal("report_1__.log", reserved.FileName);
                Assert.Equal(18, reserved.SizeBytes);
            });
    }

    [Theory]
    [InlineData("Re: Fwd: AW: [TL-12] Printer jams", "Printer jams")]
    [InlineData("RE: RE: Re: Printer", "Printer")]
    [InlineData("SV: Skrivare", "Skrivare")]
    [InlineData("WG: Drucker", "Drucker")]
    [InlineData("Re[2]: Printer", "Printer")]
    [InlineData("TR : Imprimante", "Imprimante")]
    [InlineData("Regarding the printer", "Regarding the printer")]
    [InlineData("Fwdlike subject: no prefix", "Fwdlike subject: no prefix")]
    [InlineData("  Re:   Spaces   inside  ", "Spaces inside")]
    public void Subjects_lose_reply_and_forward_prefixes_and_the_ticket_tag(string subject, string expected)
    {
        Assert.Equal(expected, InboundEmailParser.NormaliseSubject(subject));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Users\\priya\\report.pdf", "report.pdf")]
    [InlineData("  ...  ", "attachment")]
    [InlineData("in<voice>|2026?.pdf", "in_voice__2026_.pdf")]
    [InlineData(null, "attachment")]
    public void File_names_are_made_safe(string? name, string expected)
    {
        Assert.Equal(expected, InboundEmailParser.CleanFileName(name, "attachment"));
    }

    [Fact]
    public void Very_long_file_names_keep_their_extension()
    {
        var name = InboundEmailParser.CleanFileName(new string('a', 400) + ".xlsx", "attachment");

        Assert.Equal(200, name.Length);
        Assert.EndsWith(".xlsx", name);
    }

    [Fact]
    public void Reply_tokens_are_read_from_delivery_headers_and_lowercased()
    {
        var email = ParseText(
            "From: someone@contoso.example\r\nTo: Undisclosed recipients:;\r\nDelivered-To: support+tl77.ABCDEFGH23@HelpDesk.example\r\nSubject: Re: hi\r\n\r\nBody\r\n");

        Assert.Equal([new ReplyTokenClaim(77, "abcdefgh23", OurDomain)], email.ReplyTokens);
    }

    [Fact]
    public void A_message_with_no_usable_sender_is_not_usable()
    {
        var email = ParseText("To: support@helpdesk.example\r\nSubject: Who am I\r\n\r\nBody\r\n");

        Assert.False(email.IsUsable);
        Assert.True(email.Problems.HasFlag(InboundProblems.NoSender));
        Assert.Equal("Body", email.Text);
    }

    [Fact]
    public void Missing_subject_and_body_are_empty_not_null()
    {
        var email = ParseText("From: someone@contoso.example\r\nTo: support@helpdesk.example\r\n\r\n");

        Assert.True(email.IsUsable);
        Assert.Equal("", email.Subject);
        Assert.Equal("", email.NormalisedSubject);
        Assert.Equal("", email.Text);
        Assert.Equal("", email.ReplyText);
        Assert.Null(email.SubjectTicketTag);
    }

    [Fact]
    public void Invisible_and_control_characters_are_removed_from_the_text()
    {
        var email = ParseText(
            "From: someone@contoso.example\r\nTo: support@helpdesk.example\r\nSubject: x\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nPay\u200Bpal \u202Eevil\u202C ok\u0007\r\n\r\n\r\n\r\nEnd\r\n");

        Assert.Equal("Paypal evil ok\n\nEnd", email.Text);
    }

    [Fact]
    public void Text_over_the_limit_is_cut_with_a_note()
    {
        var body = string.Join("\r\n", Enumerable.Range(0, 400).Select(i => $"Line {i} of a long log paste"));
        var email = ParseText($"From: someone@contoso.example\r\nTo: support@helpdesk.example\r\nSubject: Logs\r\n\r\n{body}\r\n", InboundLimits.Default with { MaxBodyCharacters = 1000 });

        Assert.True(email.IsUsable);
        Assert.True(email.Problems.HasFlag(InboundProblems.BodyTruncated));
        Assert.True(email.Text.Length <= 1000);
        Assert.EndsWith(InboundText.ShortenedNote, email.Text);
        Assert.EndsWith(InboundText.ShortenedNote, email.ReplyText);
    }
}
