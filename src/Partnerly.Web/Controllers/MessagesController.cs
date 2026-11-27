using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record MessagesPage(IReadOnlyList<ThreadSummary> Threads, ConversationDto? Open);

/// <summary>One conversation per partnership. Sending posts to Partnerships/Message (message.send, re-checked in the service).</summary>
public sealed class MessagesController(PartnershipService deals) : PartnerlyController
{
    [RequirePermission(Permissions.MessageRead)]
    public async Task<IActionResult> Index() => Show(await deals.ThreadsAsync(Actor), threads => View(new MessagesPage(threads, null)));

    [RequirePermission(Permissions.MessageRead)]
    public async Task<IActionResult> Thread(Guid id)
    {
        var conversation = await deals.ConversationAsync(Actor, id);
        if (!conversation.Succeeded) return Show(conversation, _ => NotFound());
        return Show(await deals.ThreadsAsync(Actor), threads => View("Index", new MessagesPage(threads, conversation.Value)));
    }
}
