using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record SocialDto(Guid Id, string Platform, string Handle, string Url, long? Followers, DateOnly? MeasuredOn);
public sealed record PortfolioDto(Guid Id, string Title, string? Description, bool HasImage, string? ExternalUrl);
public sealed record RateDto(Guid Id, string Service, decimal Amount, string Currency);

/// <summary>The owner's editable profile ("My profile").</summary>
public sealed record MyProfileDto(Guid Id, WorkspaceType Type, string Name, string City, string Specialty, string Bio, bool Listed, bool ShowRates,
    IReadOnlyList<string> Categories, IReadOnlyList<string> Languages, IReadOnlyList<SocialDto> Socials, IReadOnlyList<PortfolioDto> Portfolio,
    IReadOnlyList<RateDto> Rates, bool HasAvatar, bool HasCover)
{
    public long? Followers => Socials.Any(s => s.Followers != null) ? Socials.Sum(s => s.Followers ?? 0) : null;
}

public sealed record UpdateProfileRequest(string? Name, string? City, string? Specialty, string? Bio, bool Listed, IReadOnlyList<string>? Categories = null,
    IReadOnlyList<string>? Languages = null);
public sealed record AddSocialRequest(string? Platform, string? Handle, string? Url, long? Followers, DateOnly? MeasuredOn);
public sealed record AddPortfolioRequest(string? Title, string? Description, string? Url);

public enum ProfileImage { Avatar, Cover }

/// <summary>
/// "My profile" (workspace.manage): details, categories, languages, avatar and cover, social accounts with self-reported
/// follower counts, portfolio items and (creators) the rate card. Images go through the V2a upload rules (images only).
/// Public reads of images check that the profile is public, or that it is the reader's own workspace.
/// </summary>
public sealed class ProfileService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly FileService files;

    internal ProfileService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, FileService files)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.files = files;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Result<MyProfileDto>> GetMineAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        return await LoadAsync(actor.Workspace);
    }

    internal async Task<MyProfileDto> LoadAsync(Guid id)
    {
        var w = await data.Workspaces.AsNoTracking().SingleAsync(x => x.Id == id);
        var categories = await data.WorkspaceCategories.AsNoTracking().Where(c => c.WorkspaceId == id).Select(c => c.Category).ToListAsync();
        var languages = await data.WorkspaceLanguages.AsNoTracking().Where(l => l.WorkspaceId == id).Select(l => l.Code).ToListAsync();
        var socials = await data.SocialAccounts.AsNoTracking().Where(s => s.WorkspaceId == id).OrderBy(s => s.CreatedUtc)
            .Select(s => new SocialDto(s.Id, s.Platform, s.Handle, s.Url, s.Followers, s.MeasuredOn)).ToListAsync();
        var portfolio = await data.PortfolioItems.AsNoTracking().Where(p => p.WorkspaceId == id).OrderBy(p => p.SortOrder).ThenBy(p => p.CreatedUtc)
            .Select(p => new PortfolioDto(p.Id, p.Title, p.Description, p.FileId != null, p.ExternalUrl)).ToListAsync();
        var rates = await data.RateCard.AsNoTracking().Where(r => r.WorkspaceId == id).OrderBy(r => r.Amount)
            .Select(r => new RateDto(r.Id, r.Service, r.Amount, r.Currency)).ToListAsync();
        return new MyProfileDto(w.Id, w.Type, w.Name, w.City, w.Specialty, w.Bio, w.Listed, w.ShowRates,
            ProfileRules.Categories.Where(categories.Contains).ToList(), ProfileRules.Languages.Select(l => l.Code).Where(languages.Contains).ToList(),
            socials, portfolio, rates, w.AvatarFileId != null, w.CoverFileId != null);
    }

    public async Task<Result> UpdateAsync(ActorContext actor, UpdateProfileRequest request)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        var name = request.Name?.Trim() ?? "";
        var city = request.City?.Trim() ?? "";
        var specialty = request.Specialty?.Trim() ?? "";
        var bio = request.Bio?.Trim() ?? "";
        if (name.Length is 0 or > Workspace.NameMax || city.Length is 0 or > Workspace.CityMax
            || specialty.Length is 0 or > Workspace.SpecialtyMax || bio.Length is 0 or > Workspace.BioMax)
            return Result.Invalid("Complete every field within its length limit.");
        IReadOnlyList<string> categories, languages;
        try
        {
            categories = ProfileRules.Pick(request.Categories, ProfileRules.Categories, ProfileRules.MaxCategories, "categories");
            languages = ProfileRules.Pick(request.Languages, ProfileRules.Languages.Select(l => l.Code).ToList(), ProfileRules.MaxLanguages, "languages");
        }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        var ws = actor.Workspace;
        var workspace = await data.Workspaces.SingleAsync(w => w.Id == ws);
        (workspace.Name, workspace.City, workspace.Specialty, workspace.Bio, workspace.Listed) = (name, city, specialty, bio, request.Listed);
        data.WorkspaceCategories.RemoveRange(await data.WorkspaceCategories.Where(c => c.WorkspaceId == ws).ToListAsync());
        data.WorkspaceCategories.AddRange(categories.Select(c => new WorkspaceCategory { WorkspaceId = ws, Category = c }));
        data.WorkspaceLanguages.RemoveRange(await data.WorkspaceLanguages.Where(l => l.WorkspaceId == ws).ToListAsync());
        data.WorkspaceLanguages.AddRange(languages.Select(l => new WorkspaceLanguage { WorkspaceId = ws, Code = l }));
        audit.Record(actor, AuditActions.ProfileUpdated, nameof(Workspace), ws, $"listed={request.Listed};categories={categories.Count};languages={languages.Count}");
        await data.SaveChangesAsync();
        return Result.Ok("Your profile was saved.");
    }

    /// <summary>Avatar or cover: one image (JPG, PNG, WEBP) through the same upload checks as every file.</summary>
    public async Task<Result> SetImageAsync(ActorContext actor, ProfileImage kind, UploadInput? upload)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        if (upload == null) return Result.Invalid("Choose an image.");
        if (FileRules.KindFromName(upload.FileName) is not { } claimed || !FileRules.IsImage(claimed)) return Result.Invalid("Upload a JPG, PNG or WEBP image.");
        var (stored, error) = await files.StoreAllAsync(actor, [upload]);
        if (error != null) return Result.Invalid(error);
        var file = stored.Single();
        data.Files.Add(file);
        var workspace = await data.Workspaces.SingleAsync(w => w.Id == actor.Workspace);
        if (kind == ProfileImage.Avatar) workspace.AvatarFileId = file.Id;
        else workspace.CoverFileId = file.Id;
        audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id, $"profile={kind};kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        if (!await files.SaveOrDiscardAsync(stored)) return Result.Conflict("The image could not be saved. Try again.");
        return Result.Ok(kind == ProfileImage.Avatar ? "Profile photo updated." : "Cover image updated.");
    }

    public async Task<Result> AddSocialAsync(ActorContext actor, AddSocialRequest request)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        if (await data.SocialAccounts.CountAsync(s => s.WorkspaceId == actor.Workspace) >= ProfileRules.MaxSocials) return Result.Invalid("Add up to six social accounts.");
        SocialAccount social;
        try { social = ProfileRules.Social(actor.Workspace, request.Platform, request.Handle, request.Url, request.Followers, request.MeasuredOn, DateOnly.FromDateTime(Now), Now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        if (await data.SocialAccounts.AnyAsync(s => s.WorkspaceId == actor.Workspace && s.Platform == social.Platform && s.Handle == social.Handle))
            return Result.Invalid("This account is already on your profile.");
        data.SocialAccounts.Add(social);
        await data.SaveChangesAsync();
        return Result.Ok("Social account added.");
    }

    public Task<Result> RemoveSocialAsync(ActorContext actor, Guid id) =>
        RemoveAsync(actor, data.SocialAccounts.Where(s => s.Id == id && s.WorkspaceId == actor.Workspace), "Social account removed.");

    public async Task<Result> AddPortfolioAsync(ActorContext actor, AddPortfolioRequest request, UploadInput? image)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        var ws = actor.Workspace;
        var count = await data.PortfolioItems.CountAsync(p => p.WorkspaceId == ws);
        if (count >= ProfileRules.MaxPortfolio) return Result.Invalid("Show up to twelve portfolio items.");
        var title = request.Title?.Trim() ?? "";
        if (title.Length is 0 or > PortfolioItem.TitleMax) return Result.Invalid("Give the work a title (up to 100 characters).");
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        if (description is { Length: > PortfolioItem.DescriptionMax }) return Result.Invalid("The description can be up to 500 characters.");
        string? url = null;
        if (!string.IsNullOrWhiteSpace(request.Url))
        {
            var (link, error) = ContentRules.Https(request.Url, "work");
            if (link == null) return Result.Invalid(error!);
            url = link;
        }
        if (image == null && url == null) return Result.Invalid("Add an image or an HTTPS link.");
        if (image != null && (FileRules.KindFromName(image.FileName) is not { } claimed || !FileRules.IsImage(claimed)))
            return Result.Invalid("Portfolio images must be JPG, PNG or WEBP.");
        var (stored, fileError) = await files.StoreAllAsync(actor, image == null ? [] : [image]);
        if (fileError != null) return Result.Invalid(fileError);
        var file = stored.SingleOrDefault();
        if (file != null)
        {
            data.Files.Add(file);
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id, $"portfolio=true;kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        }
        data.PortfolioItems.Add(new PortfolioItem
        {
            Id = Guid.NewGuid(), WorkspaceId = ws, Title = title, Description = description, FileId = file?.Id, ExternalUrl = url, SortOrder = count, CreatedUtc = Now
        });
        if (!await files.SaveOrDiscardAsync(stored)) return Result.Conflict("The item could not be saved. Try again.");
        return Result.Ok("Portfolio item added.");
    }

    public Task<Result> RemovePortfolioAsync(ActorContext actor, Guid id) =>
        RemoveAsync(actor, data.PortfolioItems.Where(p => p.Id == id && p.WorkspaceId == actor.Workspace), "Portfolio item removed.");

    public async Task<Result> AddRateAsync(ActorContext actor, string? service, decimal amount)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        if (actor.WorkspaceType != WorkspaceType.Creator) return Result.Forbidden("Only creators publish a rate card.");
        if (await data.RateCard.CountAsync(r => r.WorkspaceId == actor.Workspace) >= ProfileRules.MaxRates) return Result.Invalid("List up to ten services.");
        RateCardItem rate;
        try { rate = ProfileRules.Rate(actor.Workspace, service, amount, Now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.RateCard.Add(rate);
        await data.SaveChangesAsync();
        return Result.Ok("Rate added.");
    }

    public Task<Result> RemoveRateAsync(ActorContext actor, Guid id) =>
        RemoveAsync(actor, data.RateCard.Where(r => r.Id == id && r.WorkspaceId == actor.Workspace), "Rate removed.");

    /// <summary>Profile entries (not history): only the owning workspace removes them; another workspace's id is 404.</summary>
    private async Task<Result> RemoveAsync<T>(ActorContext actor, IQueryable<T> query, string message) where T : class
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        var row = await query.SingleOrDefaultAsync();
        if (row == null) return Result.NotFound();
        data.Remove(row);
        await data.SaveChangesAsync();
        return Result.Ok(message);
    }

    /// <summary>Avatar, cover or portfolio image of a public profile (anyone), or of the reader's own workspace. Else 404.</summary>
    public async Task<Result<FileDownload>> ImageAsync(ActorContext? actor, Guid workspaceId, string kind, Guid? item = null)
    {
        var own = actor is { HasWorkspace: true } && actor.WorkspaceId == workspaceId;
        var w = await data.Workspaces.AsNoTracking().Where(x => x.Id == workspaceId)
            .Select(x => new { Public = x.Listed && !x.HiddenByModerator && x.Status == WorkspaceStatus.Active, x.AvatarFileId, x.CoverFileId }).SingleOrDefaultAsync();
        if (w == null || (!w.Public && !own)) return Result.NotFound();
        var fileId = kind switch
        {
            "avatar" => w.AvatarFileId,
            "cover" => w.CoverFileId,
            "portfolio" when item is { } i => await data.PortfolioItems.Where(p => p.Id == i && p.WorkspaceId == workspaceId).Select(p => p.FileId).SingleOrDefaultAsync(),
            _ => null
        };
        if (fileId is not { } id) return Result.NotFound();
        var kindOf = await data.Files.AsNoTracking().Where(f => f.Id == id).Select(f => (FileKind?)f.Kind).SingleOrDefaultAsync();
        if (kindOf is not { } k || !FileRules.IsImage(k)) return Result.NotFound();
        return await files.OpenPublicAsync(id);
    }
}
