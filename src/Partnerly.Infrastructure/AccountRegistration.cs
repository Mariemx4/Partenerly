using Microsoft.AspNetCore.Identity;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Infrastructure;

public enum RegistrationOutcome { Created, AlreadyRegistered, Rejected }

public sealed record RegistrationResult(RegistrationOutcome Outcome, IdentityUser<Guid>? User, IReadOnlyList<string> Errors);

/// <summary>Creates the Identity account and its first workspace in one transaction.</summary>
public sealed class AccountRegistration(PartnerlyDbContext db, UserManager<IdentityUser<Guid>> users, OnboardingService onboarding, AccountService accounts)
{
    public async Task<RegistrationResult> RegisterAsync(string email, string password, string workspaceName, WorkspaceType type, string? ip)
    {
        email = email.Trim();
        var user = new IdentityUser<Guid> { Id = Guid.NewGuid(), Email = email, UserName = email };
        await using var transaction = await db.Database.BeginTransactionAsync();
        // UserManager validates the password before checking for duplicates, so policy errors never depend on whether the email exists.
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            if (created.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
                return new(RegistrationOutcome.AlreadyRegistered, await users.FindByEmailAsync(email), []);
            return new(RegistrationOutcome.Rejected, null, created.Errors.Select(e => e.Description).ToList());
        }
        var workspace = await onboarding.CreateWorkspaceAsync(user.Id, new NewWorkspaceRequest(workspaceName, type), ip);
        if (!workspace.Succeeded) return new(RegistrationOutcome.Rejected, null, [workspace.Message!]);
        // The form required the checkbox; the acceptance of the current versions commits with the account.
        await accounts.AcceptCurrentAsync(user.Id, ip);
        await transaction.CommitAsync();
        return new(RegistrationOutcome.Created, user, []);
    }
}
