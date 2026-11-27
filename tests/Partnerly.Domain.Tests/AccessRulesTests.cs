using Partnerly.Domain;
using Xunit;

namespace Partnerly.Domain.Tests;

public sealed class AccessRulesTests
{
    private static readonly DateTime Now = new(2026, 11, 27, 9, 0, 0, DateTimeKind.Utc);

    private static Invitation Pending(string email = "Member@Example.test") => new()
    {
        Id = Guid.NewGuid(), Email = Invitation.NormalizeEmail(email), CreatedUtc = Now, ExpiresUtc = Now + Invitation.Lifetime
    };

    [Fact]
    public void Invitation_is_accepted_once_by_the_invited_address()
    {
        var invitation = Pending();
        var user = Guid.NewGuid();
        invitation.Accept(user, " member@example.TEST ", Now.AddDays(1));
        Assert.Equal(InvitationStatus.Accepted, invitation.Status);
        Assert.Equal(user, invitation.AcceptedBy);
        var reuse = Assert.Throws<WorkflowException>(() => invitation.Accept(user, "member@example.test", Now.AddDays(1)));
        Assert.Equal(Invitation.InvalidMessage, reuse.Message);
    }

    [Fact]
    public void Expired_invitation_is_denied_and_marked_expired()
    {
        var invitation = Pending();
        Assert.Throws<WorkflowException>(() => invitation.Accept(Guid.NewGuid(), "member@example.test", Now + Invitation.Lifetime));
        Assert.Equal(InvitationStatus.Expired, invitation.Status);
        Assert.Equal(TimeSpan.FromDays(7), Invitation.Lifetime);
    }

    [Fact]
    public void Invitation_for_another_address_is_denied()
    {
        var invitation = Pending();
        Assert.Throws<WorkflowException>(() => invitation.Accept(Guid.NewGuid(), "someone@example.test", Now));
        Assert.Equal(InvitationStatus.Pending, invitation.Status);
    }

    [Fact]
    public void Roles_are_grantable_only_within_the_actors_permissions()
    {
        var held = new HashSet<string> { Permissions.CampaignRead, Permissions.CampaignCreate };
        Assert.True(RoleRules.CanGrant(held, [Permissions.CampaignRead]));
        Assert.False(RoleRules.CanGrant(held, [Permissions.CampaignRead, Permissions.PaymentConfirm]));
    }

    [Fact]
    public void Last_owner_rule()
    {
        RoleRules.EnsureOwnerRemains(1);
        Assert.Throws<WorkflowException>(() => RoleRules.EnsureOwnerRemains(0));
    }

    [Fact]
    public void Every_workspace_type_has_exactly_one_owner_role_and_creators_have_no_staff_roles()
    {
        foreach (var type in Enum.GetValues<WorkspaceType>())
            Assert.Single(RoleCatalog.Roles, r => r.WorkspaceType == type && r.Code == RoleCatalog.OwnerCode);
        Assert.Single(RoleCatalog.Roles, r => r.WorkspaceType == WorkspaceType.Creator);
        Assert.All(RoleCatalog.Roles.SelectMany(r => r.Permissions), p => Assert.Contains(RoleCatalog.Permissions, d => d.Code == p));
    }
}
