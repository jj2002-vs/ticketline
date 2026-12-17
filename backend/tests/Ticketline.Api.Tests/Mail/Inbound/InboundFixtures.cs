using System.Text;
using Ticketline.Api.Mail.Inbound;

namespace Ticketline.Api.Tests.Mail.Inbound;

/// <summary>Sample emails in <c>Fixtures/</c>, written for these tests in the style of each mail app.</summary>
internal static class InboundFixtures
{
    public const string OurDomain = "helpdesk.example";

    public static ParsedInboundEmail Parse(string fileName, InboundLimits? limits = null)
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Mail", "Inbound", "Fixtures", fileName));
        return InboundEmailParser.ParseRaw(stream, limits);
    }

    public static ParsedInboundEmail ParseText(string raw, InboundLimits? limits = null)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(raw));
        return InboundEmailParser.ParseRaw(stream, limits);
    }
}
