using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step A0: content review uses content.approve / content.submit, not proposal.read.</summary>
public sealed class V2aA0Tests(World w) : IClassFixture<World>
{
    [Fact]
    public async Task Content_manager_reviews_work_without_proposal_read()
    {
        Assert.False(w.BrandContent.Has(Permissions.ProposalRead));
        var id = await w.NewDealAsync(DealStage.Submitted);
        var allowed = await w.Change(id, w.BrandContent, DealStage.Accepted); // request changes
        Assert.True(allowed.Succeeded, allowed.Message);
    }

    [Fact]
    public async Task Content_manager_cannot_accept_commercial_terms_or_complete()
    {
        var proposed = await w.NewDealAsync();
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(proposed, w.BrandContent, DealStage.Accepted)).Status);
        var submitted = await w.NewDealAsync(DealStage.Submitted);
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(submitted, w.BrandContent, DealStage.Completed)).Status);
    }

    [Fact]
    public async Task Viewer_without_content_approve_cannot_request_changes_and_outsiders_get_404()
    {
        var id = await w.NewDealAsync(DealStage.Submitted);
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(id, w.BrandViewer, DealStage.Accepted)).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Change(id, w.Outsider, DealStage.Accepted)).Status);
    }
}
