using System.Net.Mail;

namespace Partnerly.Web.Services;

// Local Compose captures mail in Mailpit. A configured public origin keeps token URLs independent of the request Host header.
public sealed class AccountMail(IConfiguration configuration)
{
    public async Task SendAsync(string address, string subject, string path)
    {
        var url = new Uri(new Uri(configuration["Mail:Origin"]!), path);
        using var client = new SmtpClient(configuration["Mail:Host"], configuration.GetValue<int>("Mail:Port"));
        using var message = new MailMessage("accounts@partnerly.example", address, subject, $"{subject}\n\n{url.AbsoluteUri}");
        await client.SendMailAsync(message);
    }
}
