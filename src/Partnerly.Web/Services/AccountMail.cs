using System.Net.Mail;

namespace Partnerly.Web.Services;

public interface IAccountMail
{
    /// <summary>Sends <paramref name="body"/> followed by an absolute link built from <paramref name="path"/> and Mail:Origin.</summary>
    Task SendAsync(string address, string subject, string body, string path);
}

// Local Compose captures mail in Mailpit. A configured public origin keeps token URLs independent of the request Host header.
// Links carry one-time tokens: they are never logged.
public sealed class AccountMail(IConfiguration configuration, ILogger<AccountMail> logger) : IAccountMail
{
    public async Task SendAsync(string address, string subject, string body, string path)
    {
        var url = new Uri(new Uri(configuration["Mail:Origin"]!), path);
        using var client = new SmtpClient(configuration["Mail:Host"], configuration.GetValue<int>("Mail:Port"));
        using var message = new MailMessage(configuration["Mail:From"] ?? "accounts@partnerly.example", address, subject,
            $"{body}\n\n{url.AbsoluteUri}");
        try { await client.SendMailAsync(message); }
        catch (SmtpException ex)
        {
            // Do not reveal delivery problems (or account existence) to the visitor; log without the tokenized link.
            logger.LogError(ex, "Account email '{Subject}' could not be sent.", subject);
        }
    }
}
