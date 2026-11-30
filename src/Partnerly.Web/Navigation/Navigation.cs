using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Navigation;

/// <summary>One destination in the signed-in frame. <see cref="Permission"/> null means "any active membership".</summary>
/// <see cref="Home"/>: checked against the member's own role (team management), not the client scope's permissions.
public sealed record NavItem(string Key, string Label, string Controller, string Action, string Icon, string? Permission,
    bool MobileOnly = false, bool Home = false)
{
    // Controllers that hold several menu destinations: only the exact action is "current" there.
    private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase) { "Workspace", "Records", "Soon" };

    /// <summary>A page may name its menu item explicitly (ViewData["Nav"]); otherwise the route decides.</summary>
    public bool IsActive(string? controller, string? action, string? navKey) =>
        navKey != null
            ? navKey == Key
            : string.Equals(controller, Controller, StringComparison.OrdinalIgnoreCase)
              && (string.Equals(action, Action, StringComparison.OrdinalIgnoreCase) || (Action == "Index" && !Shared.Contains(Controller)));
}

public sealed record NavGroup(string Label, IReadOnlyList<NavItem> Items);

/// <summary>A bottom-bar shortcut (under 800px): a destination with a short label.</summary>
public sealed record NavShortcut(NavItem Item, string ShortLabel, string Icon);

/// <summary>
/// The menu of the prototype's shell(), per workspace type, filtered by the actor's permissions. Hiding an item is only
/// presentation: every destination keeps its own access marker and service check.
/// </summary>
public static class Menu
{
    private static NavItem Overview => new("overview", "Overview", "Workspace", "Index", "overview", null);
    private static NavItem Discover(string label) => new("discover", label, "Discover", "Index", "discover", Permissions.DirectoryRead);
    private static NavItem Campaigns(string label) => new("campaigns", label, "Campaigns", "Index", "campaign", Permissions.CampaignRead);
    private static NavItem Proposals => new("proposals", "Proposals", "Partnerships", "Index", "proposal", Permissions.ProposalRead);
    private static NavItem Messages => new("messages", "Messages", "Messages", "Index", "messages", Permissions.MessageRead);
    private static NavItem Collaborations => new("collaborations", "Collaborations", "Collaborations", "Index", "work", Permissions.CollaborationRead);
    private static NavItem Calendar => new("calendar", "Calendar", "Records", "Calendar", "calendar", Permissions.CalendarRead);
    private static NavItem Finances(string label) => new("finances", label, "Records", "Finance", "finances", Permissions.FinanceRead);
    /// <summary>The agency Finances page (agency fees, creator payments, client budgets): the member's own role decides.</summary>
    private static NavItem AgencyFinances => new("finances", "Finances", "Finances", "Index", "finances", Permissions.FinanceRead, Home: true);
    private static NavItem Reports => new("reports", "Reports", "Reports", "Index", "reports", Permissions.ReportRead);
    private static NavItem Relationships => new("relationships", "Relationships", "Relationships", "Index", "relationships", Permissions.CollaborationRead);
    private static NavItem Team => new("team", "Team", "Members", "Index", "team", Permissions.TeamInvite, Home: true);
    private static NavItem Access(string label) => new("access", label, "Access", "Index", "access", Permissions.MandateManage);
    private static NavItem Clients => new("clients", "Clients", "Clients", "Index", "client", null);
    private static NavItem Creators => new("creators", "Creators", "Creators", "Index", "team", null);
    private static NavItem Notifications => new("notifications", "Notifications", "Workspace", "Notifications", "bell", null, MobileOnly: true);
    private static NavItem Profile => new("profile", "My profile", "Workspace", "Profile", "profile", Permissions.WorkspaceManage);
    private static NavItem Settings => new("settings", "Settings", "Settings", "Index", "settings", null);
    private static NavItem Future => Soon("future", "Future features", "future", null);

    private static NavItem Soon(string key, string label, string icon, string? permission) =>
        new(key, label, "Soon", char.ToUpperInvariant(key[0]) + key[1..], icon, permission);

    public static IReadOnlyList<NavGroup> For(ActorContext actor)
    {
        // The menu follows the member's own workspace: an agency acting for a client keeps the agency menu.
        IEnumerable<NavGroup> groups = actor.HomeWorkspaceType switch
        {
            WorkspaceType.Brand =>
            [
                new("Workspace", [Overview, Discover("Discover creators"), Campaigns("Campaigns"), Proposals, Messages]),
                new("Manage", [Collaborations, Calendar, Finances("Finances"), Reports, Relationships, Team, Access("Agency access")]),
                new("Account", [Notifications, Profile, Settings, Future]),
            ],
            WorkspaceType.Creator =>
            [
                new("Workspace", [Overview, Discover("Discover brands"), Campaigns("Opportunities"), Proposals, Messages]),
                new("Manage", [Collaborations, Calendar, Finances("Earnings"), Reports, Relationships, Access("Representation")]),
                new("Account", [Notifications, Profile, Settings, Future]),
            ],
            WorkspaceType.Agency =>
            [
                new("Workspace", [Overview, Clients,
                    Creators, Discover("Discover"), Campaigns("Campaigns"), Proposals, Messages]),
                new("Manage", [Collaborations, Calendar, AgencyFinances, Team, Reports]),
                new("Account", [Notifications, Profile, Settings, Future]),
            ],
            _ => []
        };
        var visible = groups.Select(g => g with { Items = g.Items.Where(i => Allowed(actor, i)).ToList() }).ToList();
        if (actor.IsModerator)
            visible.Add(new NavGroup("Platform", PlatformItems.Where(i => Allowed(actor, i)).ToList()));
        return visible.Where(g => g.Items.Count > 0).ToList();
    }

    private static readonly NavItem[] PlatformItems =
    [
        new("moderation", "Moderation", "Moderation", "Index", "shield", PlatformPermission),
        new("users", "User accounts", "Governance", "Users", "team", PlatformPermission),
        new("disputes", "Disputes", "Moderation", "Disputes", "flag", PlatformPermission),
        new("agencies", "Agencies", "Governance", "Agencies", "client", PlatformPermission),
        new("audit", "Audit log", "Governance", "Audit", "shield", PlatformPermission),
    ];

    /// <summary>Marker used for platform items: they need a PlatformAdmins grant, not a workspace permission.</summary>
    public const string PlatformPermission = "platform:moderator";

    public static bool Allowed(ActorContext actor, NavItem item) => item.Permission switch
    {
        null => actor.HasWorkspace,
        PlatformPermission => actor.IsModerator,
        var code => item.Home ? actor.HasHome(code) : actor.Has(code)
    };

    /// <summary>The bottom tab bar of the prototype (rspDecorate): task destinations per workspace type and role.</summary>
    public static IReadOnlyList<NavShortcut> Shortcuts(ActorContext actor)
    {
        if (!actor.HasWorkspace)
            return actor.IsModerator
                ? PlatformItems.Take(1).Select(i => new NavShortcut(i, "Home", "overview"))
                    .Concat(PlatformItems.Skip(1).Take(3).Select(i => new NavShortcut(i, i.Key == "users" ? "Users" : i.Label, i.Icon))).ToList()
                : [];
        var home = new NavShortcut(Overview, "Home", "overview");
        var work = new NavShortcut(Collaborations, "Work", "work");
        var inbox = new NavShortcut(Messages, "Inbox", "messages");
        var discover = new NavShortcut(Discover("Discover"), "Discover", "discover");
        var calendar = new NavShortcut(Calendar, "Calendar", "calendar");
        var finances = new NavShortcut(actor.HomeWorkspaceType == WorkspaceType.Agency ? AgencyFinances : Finances("Finances"), "Finances", "finances");
        var campaigns = new NavShortcut(Campaigns("Campaigns"), "Campaigns", "campaign");
        List<NavShortcut> primary = actor.HomeWorkspaceType switch
        {
            WorkspaceType.Creator => [home, discover, new NavShortcut(Proposals, "Offers", "proposal"), work, inbox],
            WorkspaceType.Agency => [home, new NavShortcut(Clients, "Clients", "client"), campaigns, work, inbox],
            _ => [home, discover, campaigns, work, inbox]
        };
        if (actor.HomeWorkspaceType is WorkspaceType.Brand or WorkspaceType.Agency)
            primary = actor.RoleCode switch
            {
                "finance" => [home, finances],
                "content_manager" => [home, work, calendar, inbox],
                "viewer" => [home, discover, work, calendar],
                _ => primary
            };
        return primary.Where(s => Allowed(actor, s.Item)).ToList();
    }
}
