namespace Partnerly.Domain;

/// <summary>
/// Permission vocabulary and predefined roles. Generated from docs/architecture/02-database/002_seed_roles.sql;
/// a test compares this catalog with that file. EF seeds it in every environment through migrations (HasData).
/// </summary>
public static class RoleCatalog
{
    public const string OwnerCode = "owner";

    public sealed record PermissionDefinition(string Code, string Description);
    public sealed record RoleDefinition(Guid Id, WorkspaceType WorkspaceType, string Code, string Name, string[] Permissions);

    public static readonly PermissionDefinition[] Permissions =
    [
        new("workspace.manage", "Edit organization profile and settings"),
        new("team.invite", "Invite a member"),
        new("team.manage", "Change memberships"),
        new("subscription.manage", "Manage plan"),
        new("directory.read", "Discover and read public directory"),
        new("directory.save", "Save profiles"),
        new("campaign.read", "View campaigns"),
        new("campaign.create", "Create campaign"),
        new("campaign.update", "Edit campaign or review applications"),
        new("application.send", "Apply to campaign"),
        new("proposal.read", "View proposals"),
        new("proposal.send", "Create or counteroffer"),
        new("proposal.accept", "Accept commercial terms"),
        new("mandate.manage", "Approve or revoke agency delegation"),
        new("client.assign", "Assign agency members to mandates"),
        new("collaboration.read", "View shared collaboration"),
        new("deliverable.manage", "Add operational tasks"),
        new("content.submit", "Submit content and publication"),
        new("content.approve", "Review content"),
        new("file.share", "Share files"),
        new("message.read", "Read conversation"),
        new("message.send", "Send message"),
        new("calendar.read", "Read calendar"),
        new("calendar.manage", "Manage events and RSVP"),
        new("finance.read", "Read financial data"),
        new("payment.report", "Report transfer"),
        new("payment.confirm", "Confirm receipt"),
        new("agency_fee.manage", "Manage agency service records"),
        new("report.read", "Read results"),
        new("report.submit", "Report results"),
        new("collaboration.complete", "Confirm completion"),
        new("collaboration.cancel", "Request cancellation"),
        new("review.write", "Leave review"),
        new("case.report", "Report issue"),
    ];

    public static readonly RoleDefinition[] Roles =
    [
        new(Guid.Parse("2a000000-0000-4000-8000-000000000101"), WorkspaceType.Brand, "owner", "Owner",
            ["directory.read", "directory.save", "campaign.read", "proposal.read", "collaboration.read", "message.read", "message.send", "calendar.read", "calendar.manage", "report.read", "file.share", "case.report", "campaign.create", "campaign.update", "proposal.send", "content.approve", "deliverable.manage", "finance.read", "payment.report", "payment.confirm", "workspace.manage", "team.invite", "team.manage", "subscription.manage", "mandate.manage", "proposal.accept", "collaboration.complete", "collaboration.cancel", "review.write"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000102"), WorkspaceType.Brand, "marketing_manager", "Marketing Manager",
            ["directory.read", "directory.save", "campaign.read", "proposal.read", "collaboration.read", "message.read", "message.send", "calendar.read", "calendar.manage", "report.read", "file.share", "case.report", "campaign.create", "campaign.update", "proposal.send", "content.approve", "deliverable.manage"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000103"), WorkspaceType.Brand, "content_manager", "Content Manager",
            ["directory.read", "collaboration.read", "content.approve", "file.share", "message.read", "message.send", "calendar.read", "calendar.manage", "report.read"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000104"), WorkspaceType.Brand, "finance", "Finance",
            ["finance.read", "payment.report", "payment.confirm"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000105"), WorkspaceType.Brand, "viewer", "Viewer",
            ["directory.read", "campaign.read", "proposal.read", "collaboration.read", "calendar.read", "report.read"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000201"), WorkspaceType.Agency, "owner", "Owner",
            ["directory.read", "directory.save", "campaign.read", "proposal.read", "collaboration.read", "message.read", "message.send", "calendar.read", "calendar.manage", "report.read", "file.share", "case.report", "campaign.create", "campaign.update", "application.send", "proposal.send", "content.approve", "content.submit", "deliverable.manage", "report.submit", "finance.read", "payment.report", "payment.confirm", "workspace.manage", "team.invite", "team.manage", "subscription.manage", "mandate.manage", "proposal.accept", "collaboration.complete", "collaboration.cancel", "review.write", "client.assign", "agency_fee.manage"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000202"), WorkspaceType.Agency, "account_manager", "Account Manager",
            ["directory.read", "directory.save", "campaign.read", "proposal.read", "collaboration.read", "message.read", "message.send", "calendar.read", "calendar.manage", "report.read", "file.share", "case.report", "campaign.create", "campaign.update", "application.send", "proposal.send", "content.approve", "content.submit", "deliverable.manage", "report.submit"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000203"), WorkspaceType.Agency, "content_manager", "Content Manager",
            ["directory.read", "collaboration.read", "content.approve", "file.share", "message.read", "message.send", "calendar.read", "calendar.manage", "report.read", "content.submit", "report.submit"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000204"), WorkspaceType.Agency, "finance", "Finance",
            ["finance.read", "payment.report", "payment.confirm", "agency_fee.manage"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000205"), WorkspaceType.Agency, "viewer", "Viewer",
            ["directory.read", "campaign.read", "proposal.read", "collaboration.read", "calendar.read", "report.read"]),
        new(Guid.Parse("2a000000-0000-4000-8000-000000000301"), WorkspaceType.Creator, "owner", "Owner",
            ["directory.read", "directory.save", "campaign.read", "proposal.read", "collaboration.read", "message.read", "message.send", "calendar.read", "calendar.manage", "report.read", "file.share", "case.report", "application.send", "proposal.send", "content.submit", "report.submit", "finance.read", "payment.report", "payment.confirm", "workspace.manage", "team.invite", "team.manage", "subscription.manage", "mandate.manage", "proposal.accept", "collaboration.complete", "collaboration.cancel", "review.write"]),
    ];

    /// <summary>
    /// A row of the Team page's "Permission model": a function, the permission that lets a role read it and the ones that
    /// let it act. The table is computed from <see cref="Roles"/>, so it always shows what the roles really grant.
    /// </summary>
    public sealed record FunctionDefinition(string Label, string? ViewCode, string[] ActCodes, WorkspaceType? Only = null);

    public static readonly FunctionDefinition[] Functions =
    [
        new("Campaigns", "campaign.read", ["campaign.create", "campaign.update", "application.send"]),
        new("Proposals", "proposal.read", ["proposal.send", "proposal.accept"]),
        new("Messages", "message.read", ["message.send"]),
        new("Deliverables", "collaboration.read", ["deliverable.manage", "content.submit", "content.approve"]),
        new("Calendar", "calendar.read", ["calendar.manage"]),
        new("Reports", "report.read", ["report.submit"]),
        new("Finance", "finance.read", ["payment.report", "payment.confirm", "agency_fee.manage"]),
        new("Client assignments", null, ["client.assign"], WorkspaceType.Agency),
        new("Team", null, ["team.invite", "team.manage"]),
    ];

    public enum Access { None, View, Yes }

    /// <summary>What a role may do with a function: act ("Yes"), only read ("View") or nothing.</summary>
    public static Access Grants(RoleDefinition role, FunctionDefinition function) =>
        function.ActCodes.Any(role.Permissions.Contains) ? Access.Yes
        : function.ViewCode != null && role.Permissions.Contains(function.ViewCode) ? Access.View : Access.None;

    public static RoleDefinition Owner(WorkspaceType type) => Roles.Single(r => r.WorkspaceType == type && r.Code == OwnerCode);
}
