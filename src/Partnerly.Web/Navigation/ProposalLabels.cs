using Partnerly.Domain;

namespace Partnerly.Web.Views;

/// <summary>Proposal status words of the prototype, from the reader's side of the negotiation.</summary>
public static class ProposalLabels
{
    public static string Status(DealStage stage, bool awaitingYou, bool sentByYou, bool expired = false) => stage switch
    {
        DealStage.Proposed when expired => "Expired",
        DealStage.Proposed when awaitingYou => "Awaiting your response",
        DealStage.Proposed when sentByYou => "Sent",
        DealStage.Proposed => "Proposed",
        DealStage.Accepted => "Accepted",
        _ => Fmt.Stage(stage)
    };
}
