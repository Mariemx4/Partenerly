using Partnerly.Domain;

namespace Partnerly.Web.Views;

public static class PartnershipLinks
{
    /// <summary>Accepted, submitted and completed partnerships open as collaborations; the rest as proposals.</summary>
    public static bool IsCollaboration(DealStage stage) => stage is DealStage.Accepted or DealStage.Submitted or DealStage.Completed;
}
