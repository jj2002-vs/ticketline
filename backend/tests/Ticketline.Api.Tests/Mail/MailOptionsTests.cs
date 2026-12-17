using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Ticketline.Api.Mail;

namespace Ticketline.Api.Tests.Mail;

public sealed class MailOptionsTests
{
    private static readonly MailOptionsValidator Validator = new();

    [Fact]
    public void Nothing_needs_setting_while_mail_is_off()
    {
        Assert.True(Validator.Validate(null, new MailOptions()).Succeeded);
    }

    [Fact]
    public void A_complete_configuration_passes()
    {
        Assert.True(Validator.Validate(null, Complete()).Succeeded);
    }

    [Fact]
    public void Switching_mail_on_without_the_essentials_lists_what_is_missing()
    {
        var result = Validator.Validate(null, new MailOptions { Enabled = true });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith("Mail:From"));
        Assert.Contains(result.Failures!, f => f.StartsWith("Mail:Domain"));
        Assert.Contains(result.Failures!, f => f.StartsWith("Mail:Smtp:Host"));
    }

    [Theory]
    [InlineData("From", "not an address")]
    [InlineData("Domain", "not a domain!")]
    [InlineData("Port", "0")]
    [InlineData("Port", "70000")]
    [InlineData("Username", "relay-user")] // without a password
    [InlineData("PollSeconds", "0")]
    [InlineData("MaxAttempts", "0")]
    [InlineData("MaxAttempts", "21")]
    [InlineData("CoalesceSeconds", "-1")]
    public void Bad_values_are_refused_once_mail_is_on(string setting, string value)
    {
        var options = Complete();
        switch (setting)
        {
            case "From": options.From = value; break;
            case "Domain": options.Domain = value; break;
            case "Port": options.Smtp.Port = int.Parse(value); break;
            case "Username": options.Smtp.Username = value; options.Smtp.Password = null; break;
            case "PollSeconds": options.Outbox.PollSeconds = int.Parse(value); break;
            case "MaxAttempts": options.Outbox.MaxAttempts = int.Parse(value); break;
            case "CoalesceSeconds": options.Outbox.CoalesceSeconds = int.Parse(value); break;
        }

        Assert.True(Validator.Validate(null, options).Failed);
    }

    [Fact]
    public void The_defaults_match_the_documented_ones()
    {
        var options = new MailOptions();

        Assert.False(options.Enabled);
        Assert.Equal((587, SmtpSecurity.StartTls), (options.Smtp.Port, options.Smtp.Security));
        Assert.Equal((5, 6, 120), (options.Outbox.PollSeconds, options.Outbox.MaxAttempts, options.Outbox.CoalesceSeconds));
        Assert.True(options.Outbox.SenderEnabled);
        Assert.True(options.PlusAddressing);
    }

    private static MailOptions Complete() => new()
    {
        Enabled = true,
        From = "Ticketline <support@example.com>",
        Domain = "example.com",
        ReplyTokenKey = new string('k', MailOptionsValidator.MinReplyTokenKeyLength),
        Smtp = new MailOptions.SmtpSettings { Host = "smtp.example.com", Username = "relay", Password = "secret" },
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short-to-be-a-secret")]
    public void A_reply_token_key_of_at_least_32_characters_is_required(string? key)
    {
        var options = Complete();
        options.ReplyTokenKey = key;

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith("Mail:ReplyTokenKey"));
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class MailStartupTests(PostgresApiFactory factory)
{
    [Fact]
    public void The_api_refuses_to_start_with_mail_switched_on_but_not_configured()
    {
        using var app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mail:Enabled"] = "true",
            })));

        var error = Assert.ThrowsAny<Exception>(() => app.CreateClient());

        var validation = Assert.IsType<OptionsValidationException>(Unwrap(error));
        Assert.Contains(validation.Failures, f => f.StartsWith("Mail:Smtp:Host"));
    }

    [Fact]
    public void The_api_starts_normally_with_mail_left_off()
    {
        using var client = factory.CreateClient();
        Assert.NotNull(client);
    }

    private static Exception Unwrap(Exception error)
    {
        while (error is AggregateException { InnerException: { } inner })
        {
            error = inner;
        }

        return error;
    }
}
