using Partnerly.Domain;

namespace Partnerly.Web.Views;

/// <summary>Proposal status words of the prototype, from the reader's side of the negotiation.</summary>
public static class ProposalLabels
{
    public static string Status(DealStage stage, bool awaitingYou, bool sentByYou) => stage switch
    {
        DealStage.Proposed when awaitingYou => "Awaiting your response",
        DealStage.Proposed when sentByYou => "Sent",
        DealStage.Proposed => "Proposed",
        DealStage.Accepted or DealStage.Submitted => "Accepted",
        _ => Fmt.Stage(stage)
    };
}
