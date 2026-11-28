using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step B4: profile editing, images, socials, portfolio, rates; Discover filters and privacy; saving; relationships; settings.</summary>
public sealed class V2bProfileTests(World w) : IClassFixture<World>
{
    private Task<T> Profiles<T>(Func<ProfileService, Task<T>> f) => w.Call(f);
    private Task<T> Rel<T>(Func<RelationshipService, Task<T>> f) => w.Call(f);
    private Task<DirectorySearch> Search(DirectoryFilter? filter = null, ActorContext? viewer = null, WorkspaceType? type = WorkspaceType.Creator) =>
        w.Call<DirectoryService, DirectorySearch>(s => s.SearchAsync(null, type, null, filter, viewer));

    private static UploadInput File(string name, byte[] bytes) => new(name, bytes.Length, () => new MemoryStream(bytes));

    private async Task PublishCreatorAsync()
    {
        var r = await Profiles(s => s.UpdateAsync(w.Creator, new UpdateProfileRequest("Lina Test", "Sousse", "Beauty", "Morning routines.", true,
            ["Beauty", "Lifestyle"], ["ar", "fr"])));
        Assert.True(r.Succeeded, r.Message);
    }

    [Fact]
    public async Task Profile_details_are_validated_and_need_workspace_manage()
    {
        Assert.Equal(ResultStatus.Forbidden, (await Profiles(s => s.GetMineAsync(w.BrandMarketing))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Profiles(s => s.UpdateAsync(w.BrandViewer, new UpdateProfileRequest("X", "Y", "Z", "B", true)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.UpdateAsync(w.Creator, new UpdateProfileRequest("L", "T", "B", "Bio", true, ["Astrology"])))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.UpdateAsync(w.Creator, new UpdateProfileRequest("L", "T", "B", "Bio", true, null, ["xx"])))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.UpdateAsync(w.Creator, new UpdateProfileRequest("L", "T", "B", "Bio", true,
            ["Beauty", "Fashion", "Food", "Travel", "Gaming", "Video"])))).Status);
        await PublishCreatorAsync();
        var mine = (await Profiles(s => s.GetMineAsync(w.Creator))).Value!;
        Assert.Equal(["Beauty", "Lifestyle"], mine.Categories);
        Assert.Equal(["ar", "fr"], mine.Languages);
        Assert.Equal("Sousse", mine.City);
    }

    [Fact]
    public async Task Socials_portfolio_and_rates_follow_the_rules_and_belong_to_their_workspace()
    {
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddSocialAsync(w.Creator, new AddSocialRequest("Instagram", "lina", "http://instagram.example/lina", 100, null)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddSocialAsync(w.Creator, new AddSocialRequest("MySpace", "lina", "https://x.example/lina", 100, null)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddSocialAsync(w.Creator, new AddSocialRequest("Instagram", "li na", "https://x.example/lina", 100, null)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddSocialAsync(w.Creator, new AddSocialRequest("Instagram", "lina", "https://x.example/lina", -1, null)))).Status);
        Assert.True((await Profiles(s => s.AddSocialAsync(w.Creator, new AddSocialRequest("Instagram", "@lina.test", "https://instagram.example/lina.test", 24_000, null)))).Succeeded);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddSocialAsync(w.Creator, new AddSocialRequest("Instagram", "lina.test", "https://instagram.example/lina.test", 1, null)))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Profiles(s => s.AddRateAsync(w.Brand, "Reel", 500m))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddRateAsync(w.Creator, "Reel", 0.0001m))).Status);
        Assert.True((await Profiles(s => s.AddRateAsync(w.Creator, "Reel", 650m))).Succeeded);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddPortfolioAsync(w.Creator, new AddPortfolioRequest("Nothing", null, null), null))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddPortfolioAsync(w.Creator, new AddPortfolioRequest("Doc", null, null), File("cv.pdf", V2aFileTests.Pdf())))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.AddPortfolioAsync(w.Creator, new AddPortfolioRequest("Fake", null, null), File("fake.png", V2aFileTests.Pdf())))).Status);
        Assert.True((await Profiles(s => s.AddPortfolioAsync(w.Creator, new AddPortfolioRequest("Morning light", "Still life", "https://example.test/work"), File("w.png", V2aFileTests.Png())))).Succeeded);
        var mine = (await Profiles(s => s.GetMineAsync(w.Creator))).Value!;
        Assert.Equal(("lina.test", 24_000L), (mine.Socials.Single().Handle, mine.Socials.Single().Followers!.Value));
        Assert.True(mine.Portfolio.Single().HasImage);
        // Another workspace cannot remove them: 404, and nothing changes.
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.RemoveSocialAsync(w.Brand, mine.Socials.Single().Id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.RemoveRateAsync(w.Outsider, mine.Rates.Single().Id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.RemovePortfolioAsync(w.Brand, mine.Portfolio.Single().Id))).Status);
        Assert.Single((await Profiles(s => s.GetMineAsync(w.Creator))).Value!.Rates);
    }

    [Fact]
    public async Task Images_use_the_upload_rules_and_are_served_only_for_public_profiles()
    {
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.SetImageAsync(w.Brand, ProfileImage.Avatar, File("logo.pdf", V2aFileTests.Pdf())))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Profiles(s => s.SetImageAsync(w.Brand, ProfileImage.Avatar, File("logo.png", V2aFileTests.Jpeg())))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Profiles(s => s.SetImageAsync(w.BrandViewer, ProfileImage.Avatar, File("logo.png", V2aFileTests.Png())))).Status);
        Assert.True((await Profiles(s => s.SetImageAsync(w.Brand, ProfileImage.Cover, File("cover.webp", V2aFileTests.Webp())))).Succeeded);
        Assert.True((await Profiles(s => s.UpdateAsync(w.Brand, new UpdateProfileRequest("Maison Test", "Tunis", "Skincare", "Bio", Listed: false)))).Succeeded);
        // Private: nobody else sees the image; the owner still does.
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.ImageAsync(null, w.Brand.Workspace, "cover"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.ImageAsync(w.Creator, w.Brand.Workspace, "cover"))).Status);
        var own = await Profiles(s => s.ImageAsync(w.BrandViewer, w.Brand.Workspace, "cover"));
        Assert.True(own.Succeeded);
        Assert.Equal(("image/webp", true), (own.Value!.ContentType, own.Value.Inline));
        await own.Value.Content.DisposeAsync();
        Assert.True((await Profiles(s => s.UpdateAsync(w.Brand, new UpdateProfileRequest("Maison Test", "Tunis", "Skincare", "Bio", Listed: true)))).Succeeded);
        var shown = await Profiles(s => s.ImageAsync(null, w.Brand.Workspace, "cover"));
        Assert.True(shown.Succeeded);
        await shown.Value!.Content.DisposeAsync();
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.ImageAsync(null, w.Brand.Workspace, "avatar"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.ImageAsync(null, w.Brand.Workspace, "../secret"))).Status);
        // A collaboration file id never becomes reachable as a profile image.
        Assert.Equal(ResultStatus.NotFound, (await Profiles(s => s.ImageAsync(null, w.Brand.Workspace, "portfolio", Guid.NewGuid()))).Status);
    }

    [Fact]
    public async Task Discover_filters_and_private_profiles()
    {
        await PublishCreatorAsync();
        Assert.True((await Profiles(s => s.AddSocialAsync(w.Creator, new AddSocialRequest("TikTok", "lina.tt", "https://tiktok.example/lina", 50_000, null)))).Succeeded);
        Assert.True((await Profiles(s => s.AddRateAsync(w.Creator, "Story", 300m))).Succeeded);
        bool Found(DirectorySearch r) => r.Results.Any(p => p.Id == w.Creator.Workspace);
        Assert.True(Found(await Search(new DirectoryFilter(Category: "Beauty", City: "sous", Language: "fr", MinFollowers: 10_000, MaxRate: 400m))));
        Assert.False(Found(await Search(new DirectoryFilter(Category: "Gaming"))));
        Assert.False(Found(await Search(new DirectoryFilter(Language: "de"))));
        Assert.False(Found(await Search(new DirectoryFilter(MaxFollowers: 10))));
        Assert.False(Found(await Search(new DirectoryFilter(MinRate: 5000m))));
        // Unknown or out-of-range values are dropped, not passed on.
        var junk = await Search(new DirectoryFilter(Category: "%' OR 1=1 --", Language: "zz", MinFollowers: -5, MaxRate: -1m));
        Assert.True(junk.Filter!.IsEmpty);
        Assert.True(Found(junk));
        // Hidden rates are neither shown nor matched.
        Assert.True((await Rel(s => s.UpdateWorkspaceSettingsAsync(w.Creator, true, false, null))).Succeeded);
        Assert.Null((await Search()).Results.Single(p => p.Id == w.Creator.Workspace).FromRate);
        Assert.False(Found(await Search(new DirectoryFilter(MaxRate: 1000m))));
        Assert.Empty((await w.Call<DirectoryService, Result<DirectoryProfileDetails>>(s => s.GetAsync(w.Creator.Workspace))).Value!.Rates!);
        // Private profiles never appear, and their page is 404.
        Assert.True((await Rel(s => s.UpdateWorkspaceSettingsAsync(w.Creator, false, true, null))).Succeeded);
        Assert.False(Found(await Search()));
        Assert.Equal(ResultStatus.NotFound, (await w.Call<DirectoryService, Result<DirectoryProfileDetails>>(s => s.GetAsync(w.Creator.Workspace))).Status);
        Assert.True((await Rel(s => s.UpdateWorkspaceSettingsAsync(w.Creator, true, true, null))).Succeeded);
    }

    [Fact]
    public async Task Saving_profiles_and_the_relationships_page()
    {
        await PublishCreatorAsync();
        Assert.Equal(ResultStatus.Forbidden, (await Rel(s => s.SaveAsync(w.BrandViewer, w.Creator.Workspace))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Rel(s => s.SaveAsync(w.Brand, w.Brand.Workspace))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Rel(s => s.SaveAsync(w.Brand, Guid.NewGuid()))).Status);
        Assert.True((await Rel(s => s.SaveAsync(w.BrandMarketing, w.Creator.Workspace))).Succeeded);
        Assert.True((await Rel(s => s.SaveAsync(w.Brand, w.Creator.Workspace))).Succeeded); // already saved: harmless
        Assert.Equal(1, await w.Db.Data(d => d.SavedProfiles.CountAsync(x => x.WorkspaceId == w.Brand.Workspace && x.SavedWorkspaceId == w.Creator.Workspace)));
        Assert.Contains((await Search(viewer: w.Brand)).Saved!, id => id == w.Creator.Workspace);
        var page = (await Rel(s => s.GetAsync(w.Brand))).Value!;
        Assert.Contains(page.Saved, p => p.Id == w.Creator.Workspace);
        Assert.DoesNotContain((await Rel(s => s.GetAsync(w.Outsider))).Value!.Saved, p => p.Id == w.Creator.Workspace);

        // Past partners and reviews come from completed collaborations only.
        var id = await w.NewDealAsync(DealStage.Accepted, w.Terms(fee: 0m));
        var c = await w.Collaboration(id);
        foreach (var d in c.Deliverables)
        {
            Assert.True((await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, d.Id, d.Revision, new SubmitContentRequest("https://example.test/x", "x")))).Succeeded);
            var fresh = (await w.Collaboration(id)).Deliverables.Single(x => x.Id == d.Id);
            Assert.True((await w.Call<ContentService, Result>(s => s.ReviewAsync(w.Brand, id, d.Id, fresh.Revision, new ReviewContentRequest(fresh.Latest!.Id, ReviewDecision.Approved, null)))).Succeeded);
        }
        Assert.True((await w.Call<CompletionService, Result>(async s => await s.ConfirmAsync(w.Brand, id, (await w.Collaboration(id)).Revision))).Succeeded);
        Assert.True((await w.Call<CompletionService, Result>(async s => await s.ConfirmAsync(w.Creator, id, (await w.Collaboration(id, w.Creator)).Revision))).Succeeded);
        Assert.True((await w.Call<CompletionService, Result>(s => s.ReviewAsync(w.Creator, id, 5, "Lovely brief"))).Succeeded);
        var brand = (await Rel(s => s.GetAsync(w.Brand))).Value!;
        Assert.Contains(brand.PastPartners, p => p.CollaborationId == id && p.PartnerName == "Lina Test");
        Assert.Contains(brand.Reviews, r => r.CollaborationId == id && !r.Given && r.Stars == 5);
        Assert.Contains(id, brand.AwaitingYourReview);
        Assert.Contains((await Rel(s => s.GetAsync(w.Creator))).Value!.Reviews, r => r.CollaborationId == id && r.Given);
        Assert.Empty((await Rel(s => s.GetAsync(w.BrandFinance))) is { Succeeded: true } f ? f.Value!.PastPartners : []);
        Assert.True((await Rel(s => s.UnsaveAsync(w.Brand, w.Creator.Workspace))).Succeeded);
        Assert.DoesNotContain((await Rel(s => s.GetAsync(w.Brand))).Value!.Saved, p => p.Id == w.Creator.Workspace);
    }

    [Fact]
    public async Task Preferences_are_per_user_and_workspace_settings_need_workspace_manage()
    {
        Assert.True((await Rel(s => s.UpdatePreferencesAsync(w.BrandMarketing, new PreferencesDto(false, true, false, true, false)))).Succeeded);
        Assert.Equal(new PreferencesDto(false, true, false, true, false), await Rel(s => s.PreferencesAsync(w.BrandMarketing)));
        Assert.Equal(new PreferencesDto(true, true, true, true, true), await Rel(s => s.PreferencesAsync(w.Brand)));
        Assert.Equal(ResultStatus.Forbidden, (await Rel(s => s.UpdateWorkspaceSettingsAsync(w.BrandMarketing, false, false, null))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Rel(s => s.WorkspaceSettingsAsync(w.BrandFinance))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Rel(s => s.UpdateWorkspaceSettingsAsync(w.Brand, true, true, "not an email"))).Status);
        Assert.True((await Rel(s => s.UpdateWorkspaceSettingsAsync(w.Brand, true, true, "hello@maison.example"))).Succeeded);
        Assert.Equal("hello@maison.example", (await Rel(s => s.WorkspaceSettingsAsync(w.Brand))).Value!.ContactEmail);
        // The contact email is private: it is not part of any directory record.
        Assert.DoesNotContain("hello@maison.example", System.Text.Json.JsonSerializer.Serialize(await w.Call<DirectoryService, Result<DirectoryProfileDetails>>(s => s.GetAsync(w.Brand.Workspace))));
    }
}
