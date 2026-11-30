namespace Partnerly.Domain;

public enum MandateStatus { Pending, Active, Declined, Revoked }

/// <summary>
/// The agreement between an agency and a client workspace (brand or creator) that lets the agency act for the client
/// within the permissions of the client's accepted <see cref="MandateVersion"/>. It is never ownership or membership of
/// the client. The row holds the current state (status, active version) behind a concurrency token; every set of terms is
/// an immutable version and every client answer an immutable <see cref="MandateDecision"/>. Expiry is computed from the
/// active version's end date (<see cref="IsUsable"/>).
/// </summary>
public sealed class Mandate
{
    public Guid Id { get; init; }
    public Guid AgencyId { get; init; }
    public Workspace Agency { get; init; } = null!;
    public Guid ClientId { get; init; }
    public Workspace Client { get; init; } = null!;
    public WorkspaceType ClientType { get; init; }
    public MandateStatus Status { get; private set; } = MandateStatus.Pending;
    public Guid? ActiveVersionId { get; private set; }
    public Guid? CreatedByUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime? RevokedUtc { get; private set; }
    public Guid? RevokedByUserId { get; private set; }
    public int Revision { get; private set; }

    /// <summary>Usable for delegated work right now: active, and the accepted version's dates cover <paramref name="nowUtc"/>.</summary>
    public bool IsUsable(MandateVersion? active, DateTime nowUtc) =>
        Status == MandateStatus.Active && active != null && active.Id == ActiveVersionId && active.StartsUtc <= nowUtc
        && (active.EndsUtc == null || nowUtc < active.EndsUtc);

    internal void Activate(Guid versionId)
    {
        (Status, ActiveVersionId) = (MandateStatus.Active, versionId);
        Revision++;
    }

    internal void Decline()
    {
        Status = MandateStatus.Declined;
        Revision++;
    }

    internal void Revoke(Guid? userId, DateTime nowUtc)
    {
        (Status, RevokedUtc, RevokedByUserId) = (MandateStatus.Revoked, nowUtc, userId);
        Revision++;
    }

    /// <summary>Bumps the concurrency token (a new version was proposed) so a stale answer or a second request fails.</summary>
    public void Touch() => Revision++;
}

/// <summary>One immutable set of mandate terms. Its permissions are the immutable <see cref="MandatePermission"/> rows.</summary>
public sealed class MandateVersion
{
    public const int NoteMax = 500;

    public Guid Id { get; init; }
    public Guid MandateId { get; init; }
    public int VersionNo { get; init; }
    public bool RequiresApproval { get; init; } = true;
    public decimal? CommissionPct { get; init; }
    public decimal? ServiceFee { get; init; }
    public string Currency { get; init; } = Money.DefaultCurrency;
    public DateTime StartsUtc { get; init; }
    public DateTime? EndsUtc { get; init; }
    public string? Note { get; init; }
    public Guid? ProposedByUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
    public List<MandatePermission> Permissions { get; init; } = [];
}

/// <summary>A permission code the client delegates in one version (never a whole account).</summary>
public sealed class MandatePermission
{
    public Guid VersionId { get; init; }
    public string PermissionCode { get; init; } = "";
}

/// <summary>
/// An agency member assigned to one client mandate. Non-owners act for a client only through an active assignment; removing
/// it (Active = false) denies access on the next request. Key = membership + mandate.
/// </summary>
public sealed class ClientAssignment
{
    public Guid MembershipId { get; init; }
    public Guid MandateId { get; init; }
    public Guid AgencyId { get; init; }
    public Guid? AssignedByUserId { get; set; }
    public bool Active { get; set; } = true;
    public DateTime AssignedUtc { get; set; }
    public DateTime? RemovedUtc { get; set; }
}

/// <summary>
/// The agency's own notes about a client (Edit details): contact email, account manager, planned budget and agency fee.
/// Agency-side metadata only: it never changes the mandate or what the agency may do. Key = agency + client.
/// </summary>
public sealed class ClientDetails
{
    public const int EmailMax = 254;

    public Guid AgencyId { get; init; }
    public Guid ClientId { get; init; }
    public string? ContactEmail { get; set; }
    public Guid? AccountManagerMembershipId { get; set; }
    public decimal? Budget { get; set; }
    public decimal? AgencyFee { get; set; }
    public string Currency { get; init; } = Money.DefaultCurrency;
    public Guid? UpdatedByUserId { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public int Revision { get; set; }
}

/// <summary>An agency's shortlist of creators. It grants nothing: only an active creator mandate is authority.</summary>
public sealed class CreatorNetworkEntry
{
    public Guid AgencyId { get; init; }
    public Guid CreatorId { get; init; }
    public Guid? AddedByUserId { get; init; }
    public DateTime AddedUtc { get; init; }
}

public enum MandateAnswer { Accepted, Declined }

/// <summary>The client's immutable answer to one version (key = version id: a version is answered once).</summary>
public sealed class MandateDecision
{
    public Guid VersionId { get; init; }
    public MandateAnswer Answer { get; init; }
    public Guid DecidedByWorkspaceId { get; init; }
    public Guid? DecidedByUserId { get; init; }
    public DateTime DecidedUtc { get; init; }
}

/// <summary>What the client may delegate, shown as capabilities and stored as permission codes.</summary>
public sealed record MandateCapability(string Key, string Label, string[] Codes, bool BrandOnly = false, bool CreatorOnly = false);

/// <summary>The terms an agency proposes (invite-client / invite-creator / request-permissions dialogs).</summary>
public sealed record MandateTerms(IReadOnlyList<string> Capabilities, bool RequiresApproval, decimal? CommissionPct, decimal? ServiceFee,
    DateOnly StartsOn, DateOnly? EndsOn, string? Note);

public static class MandateRules
{
    /// <summary>
    /// The delegable capabilities. Team, subscription, workspace settings, mandates, completion, cancellation, reviews and
    /// confirming receipt of money are never delegable: they need a direct member of the client (security.md "decision
    /// algorithm"). Accepting commercial terms is its own capability so a client grants it explicitly.
    /// </summary>
    public static readonly MandateCapability[] Capabilities =
    [
        new("campaigns", "Campaigns", [Permissions.CampaignRead, Permissions.CampaignCreate, Permissions.CampaignUpdate, Permissions.ApplicationSend]),
        new("proposals", "Proposals", [Permissions.ProposalRead, Permissions.ProposalSend, Permissions.CollaborationRead]),
        new("accept", "Accept terms for the client", [Permissions.ProposalAccept]),
        new("messages", "Messages", [Permissions.MessageRead, Permissions.MessageSend]),
        new("deliverables", "Deliverables", [Permissions.CollaborationRead, Permissions.DeliverableManage, Permissions.ContentApprove,
            Permissions.ContentSubmit, Permissions.ReportSubmit, Permissions.FileShare]),
        new("calendar", "Calendar", [Permissions.CalendarRead, Permissions.CalendarManage]),
        new("finance", "Finance", [Permissions.FinanceRead, Permissions.PaymentReport]),
        new("reports", "Reports", [Permissions.ReportRead]),
    ];

    /// <summary>Always part of a mandate: the public directory is readable by everyone anyway.</summary>
    public static readonly string[] Baseline = [Permissions.DirectoryRead];

    public static readonly IReadOnlySet<string> Delegable =
        Capabilities.SelectMany(c => c.Codes).Concat(Baseline).ToHashSet(StringComparer.Ordinal);

    public static MandateCapability? Capability(string key) => Capabilities.FirstOrDefault(c => c.Key == key);

    /// <summary>Capabilities fully granted by a set of codes (for display).</summary>
    public static IReadOnlyList<MandateCapability> Granted(IEnumerable<string> codes)
    {
        var set = codes.ToHashSet(StringComparer.Ordinal);
        return Capabilities.Where(c => c.Codes.All(set.Contains)).ToList();
    }

    /// <summary>Effective permissions of a delegated actor: role ∩ mandate version ∩ delegable (rule 2).</summary>
    public static IReadOnlySet<string> Effective(IEnumerable<string> role, IEnumerable<string> mandate)
    {
        var granted = mandate.ToHashSet(StringComparer.Ordinal);
        return role.Where(p => granted.Contains(p) && Delegable.Contains(p)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Validates terms and builds the immutable version with its permission rows.</summary>
    public static MandateVersion Version(Guid mandateId, int versionNo, MandateTerms terms, Guid? userId, DateOnly today, DateTime nowUtc)
    {
        var keys = (terms.Capabilities ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToList();
        if (keys.Count == 0) throw new WorkflowException("Choose at least one permission.");
        if (keys.Any(k => Capability(k) == null)) throw new WorkflowException("Choose permissions from the list.");
        if (terms.CommissionPct is { } pct && (pct < 0 || pct > 100 || decimal.Round(pct, 2) != pct))
            throw new WorkflowException("The commission must be between 0 and 100 % (2 decimals).");
        if (terms.ServiceFee is { } fee && (fee < 0 || fee > Money.Max || decimal.Round(fee, 3) != fee))
            throw new WorkflowException("The service fee must be between 0 and 999,999,999 TND with at most 3 decimals.");
        if (terms.StartsOn < today || terms.StartsOn > today.AddYears(1)) throw new WorkflowException("Start between today and one year from now.");
        if (terms.EndsOn is { } end && (end <= terms.StartsOn || end > terms.StartsOn.AddYears(5)))
            throw new WorkflowException("The end date must be after the start date (within five years).");
        var note = string.IsNullOrWhiteSpace(terms.Note) ? null : terms.Note.Trim();
        if (note is { Length: > MandateVersion.NoteMax }) throw new WorkflowException("The note can be up to 500 characters.");
        var id = Guid.NewGuid();
        var codes = keys.SelectMany(k => Capability(k)!.Codes).Concat(Baseline).Distinct().Order(StringComparer.Ordinal);
        return new MandateVersion
        {
            Id = id, MandateId = mandateId, VersionNo = versionNo, RequiresApproval = terms.RequiresApproval, CommissionPct = terms.CommissionPct,
            ServiceFee = terms.ServiceFee, StartsUtc = terms.StartsOn.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            EndsUtc = terms.EndsOn?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), Note = note, ProposedByUserId = userId, CreatedUtc = nowUtc,
            Permissions = codes.Select(c => new MandatePermission { VersionId = id, PermissionCode = c }).ToList()
        };
    }

    public static Mandate Invite(Workspace agency, Workspace client, Guid? userId, DateTime nowUtc)
    {
        if (agency.Type != WorkspaceType.Agency) throw new SideException("Only agencies represent clients.");
        if (client.Type is not (WorkspaceType.Brand or WorkspaceType.Creator)) throw new WorkflowException("Agencies represent brands and creators.");
        if (agency.Id == client.Id) throw new WorkflowException("A workspace cannot represent itself.");
        return new Mandate
        {
            Id = Guid.NewGuid(), AgencyId = agency.Id, ClientId = client.Id, ClientType = client.Type, CreatedByUserId = userId, CreatedUtc = nowUtc
        };
    }

    /// <summary>
    /// The client answers the latest pending version. Accepting activates it and supersedes the previous accepted version
    /// in the same transaction; declining a first version declines the mandate, declining a change keeps the old terms.
    /// </summary>
    public static MandateDecision Answer(Mandate m, MandateVersion latest, int expectedVersionNo, bool alreadyAnswered, Guid actor, Guid? userId,
        MandateAnswer answer, bool confirmed, DateTime nowUtc)
    {
        if (actor != m.ClientId) throw new SideException("Only the client workspace answers its agency's terms.");
        if (userId != null && userId == latest.ProposedByUserId) throw new SideException("The person who proposed these terms cannot authorize them.");
        if (m.Status is MandateStatus.Declined or MandateStatus.Revoked) throw new WorkflowException("This agency relationship has ended.");
        if (alreadyAnswered || latest.VersionNo != expectedVersionNo) throw new StaleVersionException();
        if (!Enum.IsDefined(answer)) throw new WorkflowException("Authorize or decline the terms.");
        if (answer == MandateAnswer.Accepted)
        {
            if (!confirmed) throw new WorkflowException("Tick “I authorize these terms” to continue.");
            if (latest.EndsUtc is { } end && end <= nowUtc) throw new WorkflowException("These terms have already ended.");
            m.Activate(latest.Id);
        }
        else if (m.Status == MandateStatus.Pending) m.Decline();
        else m.Touch();
        return new MandateDecision { VersionId = latest.Id, Answer = answer, DecidedByWorkspaceId = actor, DecidedByUserId = userId, DecidedUtc = nowUtc };
    }

    public static void Revoke(Mandate m, Guid actor, Guid? userId, bool confirmed, DateTime nowUtc)
    {
        if (actor != m.ClientId) throw new SideException("Only the client workspace revokes its agency's access.");
        if (m.Status != MandateStatus.Active) throw new WorkflowException("Only active access can be revoked.");
        if (!confirmed) throw new WorkflowException("Tick “Confirm revocation” to continue.");
        m.Revoke(userId, nowUtc);
    }
}

/// <summary>
/// A client mandate an agency invitation carries. On acceptance only the mandates that are still active become
/// <see cref="ClientAssignment"/> rows. Key = invitation + mandate.
/// </summary>
public sealed class InvitationMandate
{
    public Guid InvitationId { get; init; }
    public Guid MandateId { get; init; }
}
