namespace Partnerly.Domain;

/// <summary>Permission codes used by application services and the [RequirePermission] attribute.</summary>
public static class Permissions
{
    public const string WorkspaceManage = "workspace.manage";
    public const string TeamInvite = "team.invite";
    public const string TeamManage = "team.manage";
    public const string SubscriptionManage = "subscription.manage";
    public const string DirectoryRead = "directory.read";
    public const string DirectorySave = "directory.save";
    public const string CampaignRead = "campaign.read";
    public const string CampaignCreate = "campaign.create";
    public const string CampaignUpdate = "campaign.update";
    public const string ApplicationSend = "application.send";
    public const string ProposalRead = "proposal.read";
    public const string ProposalSend = "proposal.send";
    public const string ProposalAccept = "proposal.accept";
    public const string MandateManage = "mandate.manage";
    public const string ClientAssign = "client.assign";
    public const string CollaborationRead = "collaboration.read";
    public const string DeliverableManage = "deliverable.manage";
    public const string ContentSubmit = "content.submit";
    public const string ContentApprove = "content.approve";
    public const string FileShare = "file.share";
    public const string MessageRead = "message.read";
    public const string MessageSend = "message.send";
    public const string CalendarRead = "calendar.read";
    public const string CalendarManage = "calendar.manage";
    public const string FinanceRead = "finance.read";
    public const string PaymentReport = "payment.report";
    public const string PaymentConfirm = "payment.confirm";
    public const string AgencyFeeManage = "agency_fee.manage";
    public const string ReportRead = "report.read";
    public const string ReportSubmit = "report.submit";
    public const string CollaborationComplete = "collaboration.complete";
    public const string CollaborationCancel = "collaboration.cancel";
    public const string ReviewWrite = "review.write";
    public const string CaseReport = "case.report";
}
