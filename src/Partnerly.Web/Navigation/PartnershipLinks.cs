using Partnerly.Domain;

namespace Partnerly.Web.Views;

public static class PartnershipLinks
{
    /// <summary>An accepted proposal has a collaboration (same id); the rest open as proposals.</summary>
    public static bool IsCollaboration(DealStage stage) => stage == DealStage.Accepted;
}
