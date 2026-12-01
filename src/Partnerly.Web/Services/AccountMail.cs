using System.Net;
using System.Net.Mail;
using Partnerly.Application;

namespace Partnerly.Web.Services;

public interface IAccountMail
{
    /// <summary>Sends <paramref name="body"/> followed by an absolute link built from <paramref name="path"/> and Mail:Origin.</summary>
    Task SendAsync(string address, string subject, string body, string path);

    /// <summary>Like <see cref="SendAsync"/>, but reports whether the relay accepted it (the notification outbox retries on false).</summary>
    async Task<bool> DeliverAsync(string address, string subject, string body, string path)
    {
        await SendAsync(address, subject, body, path);
        return true;
    }
}

// Local Compose captures mail in Mailpit. A configured public origin keeps token URLs independent of the request Host header.
// Production (V4b E3): Mail:EnableSsl (STARTTLS) and Mail:Username / Mail:Password from secrets, enforced at startup.
// Links carry one-time tokens: they are never logged.
public sealed class AccountMail(IConfiguration configuration, ILogger<AccountMail> logger) : IAccountMail
{
    public async Task SendAsync(string address, string subject, string body, string path)
    {
        try { await DeliverCoreAsync(address, subject, body, path); }
        catch (SmtpException ex)
        {
            // Do not reveal delivery problems (or account existence) to the visitor; log without the tokenized link.
            logger.LogError(ex, "Account email '{Subject}' could not be sent.", subject);
        }
    }

    public async Task<bool> DeliverAsync(string address, string subject, string body, string path)
    {
        try
        {
            await DeliverCoreAsync(address, subject, body, path);
            return true;
        }
        catch (SmtpException ex)
        {
            logger.LogWarning(ex, "Notification email '{Subject}' was not accepted by the relay; it will be retried.", subject);
            return false;
        }
    }

    private async Task DeliverCoreAsync(string address, string subject, string body, string path)
    {
        var url = new Uri(new Uri(configuration["Mail:Origin"]!), path);
        using var client = new SmtpClient(configuration["Mail:Host"], configuration.GetValue<int>("Mail:Port"))
        {
            EnableSsl = configuration.GetValue<bool>("Mail:EnableSsl"),
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (configuration["Mail:Username"] is { Length: > 0 } user)
            client.Credentials = new NetworkCredential(user, configuration["Mail:Password"]);
        using var message = new MailMessage(configuration["Mail:From"] ?? "accounts@partnerly.example", address, subject, $"{body}\n\n{url.AbsoluteUri}");
        await client.SendMailAsync(message);
    }
}

/// <summary>
/// Runs the notification outbox every Mail:OutboxIntervalSeconds (default 15). Each pass uses its own scope; any error
/// is logged and the next pass continues — business actions never wait for email.
/// </summary>
public sealed class NotificationEmailSender(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<NotificationEmailSender> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue<int?>("Mail:OutboxIntervalSeconds") ?? 15));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var mail = scope.ServiceProvider.GetRequiredService<IAccountMail>();
                await scope.ServiceProvider.GetRequiredService<NotificationMailService>().ProcessDueAsync(mail.DeliverAsync);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The notification email pass failed; it will run again.");
            }
            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
