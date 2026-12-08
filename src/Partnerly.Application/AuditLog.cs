using Microsoft.Extensions.Logging;
using Partnerly.Domain;

namespace Partnerly.Application;

public static class AuditActions
{
    public const string WorkspaceCreated = "workspace.created";
    public const string WorkspaceSwitchDenied = "workspace.switch_denied";
    public const string ScopeSwitchDenied = "workspace.scope_denied";
    public const string InvitationCreated = "invitation.created";
    public const string InvitationAccepted = "invitation.accepted";
    public const string InvitationRevoked = "invitation.revoked";
    public const string MembershipRoleChanged = "membership.role_changed";
    public const string MembershipRevoked = "membership.revoked";
    public const string GrantCreated = "grant.created";
    public const string GrantAccepted = "grant.accepted";
    public const string GrantRemoved = "grant.removed";
    public const string MandateProposed = "mandate.proposed";
    public const string MandateAuthorized = "mandate.authorized";
    public const string MandateDeclined = "mandate.declined";
    public const string MandateRevoked = "mandate.revoked";
    public const string ClientDetailsChanged = "client.details_changed";
    public const string ClientAssigned = "client.assigned";
    public const string ClientUnassigned = "client.unassigned";
    public const string AgencyFeeRecorded = "agency_fee.recorded";
    public const string AgencyFeeReported = "agency_fee.reported";
    public const string AgencyFeeConfirmed = "agency_fee.confirmed";
    public const string AgencyFeeRejected = "agency_fee.rejected";
    public const string AgencyFeeCancelled = "agency_fee.cancelled";
    public const string ReportsExported = "reports.exported";
    public const string ProposalCountered = "proposal.countered";
    public const string ProposalStageChanged = "proposal.stage_changed";
    public const string AgreementCreated = "agreement.created";
    public const string ProposalReleased = "proposal.released_by_client";
    public const string ProposalRefused = "proposal.refused_by_client";
    public const string PaymentReported = "payment.reported";
    public const string PaymentConfirmed = "payment.confirmed";
    public const string PaymentRejected = "payment.rejected";
    public const string PaymentDisputed = "payment.disputed";
    public const string PaymentDisputeResolved = "payment.dispute_resolved";
    public const string PaymentDisputeEscalated = "payment.dispute_escalated";
    public const string AgencyFeeDisputed = "agency_fee.disputed";
    public const string AgencyFeeDisputeResolved = "agency_fee.dispute_resolved";
    public const string AgencyFeeDisputeEscalated = "agency_fee.dispute_escalated";
    public const string MeetingScheduled = "meeting.scheduled";
    public const string MeetingRescheduled = "meeting.rescheduled";
    public const string MeetingAnswered = "meeting.answered";
    public const string MeetingCancelled = "meeting.cancelled";
    public const string ProfileUpdated = "profile.updated";
    public const string WorkspaceSettingsChanged = "workspace.settings_changed";
    public const string PasswordChanged = "account.password_changed";
    public const string EmailChangeRequested = "account.email_change_requested";
    public const string EmailChanged = "account.email_changed";
    public const string ReviewWritten = "review.written";
    public const string ContentSubmitted = "content.submitted";
    public const string ContentReviewed = "content.reviewed";
    public const string ContentPublished = "content.published";
    public const string ResultsReported = "results.reported";
    public const string FileUploaded = "file.uploaded";
    public const string FileDownloaded = "file.downloaded";
    public const string FileQuarantined = "file.quarantined";
    public const string CompletionConfirmed = "collaboration.completion_confirmed";
    public const string CancellationRequested = "collaboration.cancellation_requested";
    public const string CancellationAnswered = "collaboration.cancellation_answered";
    public const string ModerationVisibility = "moderation.visibility_changed";
    public const string PlatformAdminGranted = "platform_admin.granted";
    public const string DemoSignIn = "demo.sign_in";
    public const string MfaEnabled = "account.mfa_enabled";
    public const string MfaDisabled = "account.mfa_disabled";
    public const string RecoveryCodesGenerated = "account.recovery_codes_generated";
    public const string RecoveryCodeUsed = "account.recovery_code_used";
    public const string Reauthenticated = "account.reauthenticated";
    public const string ReauthenticationFailed = "account.reauthentication_failed";
    public const string TermsAccepted = "account.terms_accepted";
    public const string PlanAssigned = "subscription.plan_assigned";
    public const string DataExported = "account.data_exported";
    public const string DataExportDownloaded = "account.data_export_downloaded";
    public const string AccountDeleted = "account.deleted";
    public const string WorkspaceArchived = "workspace.archived";
    public const string CaseReported = "case.reported";
    public const string CaseAssigned = "case.assigned";
    public const string CaseNoteAdded = "case.note_added";
    public const string CaseDecided = "case.decided";

    /// <summary>Actions also written to the log at Warning, so log-based alerts see them (nothing watches the table).</summary>
    public static readonly IReadOnlySet<string> Alerting = new HashSet<string>
        { WorkspaceSwitchDenied, ScopeSwitchDenied, ReauthenticationFailed, FileQuarantined };
}

/// <summary>
/// Append-only audit trail. Entries are added to the current unit of work so they commit atomically with the change
/// they describe. There is deliberately no update or delete path; the database also rejects UPDATE and DELETE.
/// </summary>
internal interface IAuditLog
{
    void Record(ActorContext actor, string action, string entityType, object? entityId, string? details = null);
    void Record(Guid? userId, Guid? workspaceId, string? ip, string action, string entityType, object? entityId, string? details = null);
    /// <summary>Writes an entry immediately, for denials that have no other change to commit with.</summary>
    Task RecordNowAsync(Guid? userId, Guid? workspaceId, string? ip, string action, string entityType, object? entityId, string? details = null);
}

internal sealed class AuditLog(IPartnerlyData data, TimeProvider clock, ILogger<AuditLog> logger) : IAuditLog
{
    /// <summary>Records the acting and represented workspace, the membership and, when delegated, the exact mandate version (rule 7).</summary>
    public void Record(ActorContext actor, string action, string entityType, object? entityId, string? details = null)
    {
        Alert(action, actor.UserId, actor.WorkspaceId, entityType, entityId);
        data.AuditEntries.Add(new AuditEntry
        {
            OccurredUtc = clock.GetUtcNow().UtcDateTime, UserId = actor.UserId, WorkspaceId = actor.WorkspaceId, ActingWorkspaceId = actor.HomeWorkspaceId,
            MembershipId = actor.MembershipId, MandateVersionId = actor.Delegation?.MandateVersionId, IpAddress = Truncate(actor.IpAddress, 64),
            Action = action, EntityType = entityType, EntityId = Truncate(entityId?.ToString(), 64), Details = Truncate(details, 500)
        });
    }

    public void Record(Guid? userId, Guid? workspaceId, string? ip, string action, string entityType, object? entityId, string? details = null)
    {
        Alert(action, userId, workspaceId, entityType, entityId);
        data.AuditEntries.Add(new AuditEntry
        {
            OccurredUtc = clock.GetUtcNow().UtcDateTime, UserId = userId, WorkspaceId = workspaceId, IpAddress = Truncate(ip, 64),
            Action = action, EntityType = entityType, EntityId = Truncate(entityId?.ToString(), 64), Details = Truncate(details, 500)
        });
    }

    public async Task RecordNowAsync(Guid? userId, Guid? workspaceId, string? ip, string action, string entityType, object? entityId, string? details = null)
    {
        Record(userId, workspaceId, ip, action, entityType, entityId, details);
        await data.SaveChangesAsync();
    }

    // Ids only: details and IPs stay in the audit table.
    private void Alert(string action, Guid? userId, Guid? workspaceId, string entityType, object? entityId)
    {
        if (AuditActions.Alerting.Contains(action))
            logger.LogWarning("Security event {AuditAction} by user {UserId} in workspace {WorkspaceId} on {EntityType} {EntityId}",
                action, userId, workspaceId, entityType, entityId);
    }

    private static string? Truncate(string? value, int max) => value is { Length: > 0 } && value.Length > max ? value[..max] : value;
}
