using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Partnerly.Application;

public static class DependencyInjection
{
    /// <summary>Registers the use-case services. Their constructors are internal so only this assembly wires the data contract.</summary>
    public static IServiceCollection AddPartnerlyApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAuditLog>(sp => new AuditLog(sp.GetRequiredService<IPartnerlyData>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<AuditLog>>()));
        services.AddScoped(sp => new ActorResolver(Data(sp), Audit(sp), Clock(sp)));
        services.AddScoped(sp => new OnboardingService(Data(sp), Clock(sp), Audit(sp)));
        services.TryAddSingleton(new PlanSettings());
        services.AddScoped(sp => new Entitlements(Data(sp), Clock(sp), sp.GetRequiredService<PlanSettings>()));
        services.AddScoped(sp => new PlanService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<Entitlements>(), sp.GetRequiredService<PlanSettings>()));
        services.AddScoped(sp => new TeamService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<Entitlements>()));
        services.AddScoped(sp => new PlatformAdminService(Data(sp), Clock(sp), Audit(sp)));
        services.AddScoped(sp => new DirectoryService(Data(sp)));
        services.AddScoped(sp => new WorkspaceService(Data(sp), sp.GetRequiredService<ActorResolver>(), Clock(sp)));
        services.AddScoped(sp => new CampaignService(Data(sp), Clock(sp), sp.GetRequiredService<Entitlements>()));
        services.AddScoped(sp => new PartnershipService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<Entitlements>()));
        services.AddScoped(sp => new CollaborationService(Data(sp), Clock(sp), sp.GetRequiredService<PaymentService>(), sp.GetRequiredService<CalendarService>()));
        services.TryAddSingleton(new FileLimits());
        services.AddScoped(sp => new FileScanService(Data(sp), sp.GetRequiredService<IFileStore>(), sp.GetRequiredService<IMalwareScanner>(), Clock(sp), Audit(sp)));
        services.AddScoped(sp => new FileService(Data(sp), sp.GetRequiredService<IFileStore>(), sp.GetRequiredService<FileLimits>(), Clock(sp), Audit(sp),
            sp.GetRequiredService<FileScanService>()));
        services.AddScoped(sp => new ContentService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<FileService>()));
        services.AddScoped(sp => new CompletionService(Data(sp), Clock(sp), Audit(sp)));
        services.AddScoped(sp => new NotificationService(Data(sp), Clock(sp)));
        services.AddScoped(sp => new NotificationMailService(Data(sp), Clock(sp), sp.GetRequiredService<ActorResolver>()));
        services.AddScoped(sp => new ProfileService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<FileService>()));
        services.AddScoped(sp => new RelationshipService(Data(sp), Clock(sp), Audit(sp)));
        services.AddScoped(sp => new CalendarService(Data(sp), Clock(sp), Audit(sp)));
        services.AddScoped(sp => new AgencyFeeService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<FileService>()));
        services.AddScoped(sp => new PaymentService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<FileService>(), sp.GetRequiredService<AgencyFeeService>()));
        services.AddScoped(sp => new AccessService(Data(sp), Audit(sp)));
        services.AddScoped(sp => new MandateService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<Entitlements>()));
        services.AddScoped(sp => new MandateExpiryService(Data(sp), Clock(sp)));
        services.AddScoped(sp => new AgencyService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<ActorResolver>(), sp.GetRequiredService<MandateService>(),
            sp.GetRequiredService<CampaignService>(), sp.GetRequiredService<CollaborationService>(), sp.GetRequiredService<PaymentService>(),
            sp.GetRequiredService<AgencyFeeService>()));
        services.AddScoped(sp => new ReportService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<ActorResolver>()));
        services.AddScoped(sp => new ModerationService(Data(sp), Audit(sp)));
        services.AddScoped(sp => new GovernanceService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<FileService>(), sp.GetRequiredService<CaseService>(), sp.GetRequiredService<IStaffAccountSecurity>()));
        services.AddScoped(sp => new CaseService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<FileService>()));
        services.AddScoped(sp => new DisputeCaseService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<CaseService>(), sp.GetRequiredService<FileService>()));
        services.AddScoped(sp => new AccountAuditService(Audit(sp)));
        services.TryAddSingleton(new LegalVersions("2026-12-01", "2026-12-01"));
        services.AddScoped(sp => new AccountService(Data(sp), Clock(sp), Audit(sp), sp.GetRequiredService<IFileStore>(), sp.GetRequiredService<IStaffAccountSecurity>(),
            sp.GetRequiredService<LegalVersions>()));
        return services;
    }

    private static IPartnerlyData Data(IServiceProvider sp) => sp.GetRequiredService<IPartnerlyData>();
    private static TimeProvider Clock(IServiceProvider sp) => sp.GetRequiredService<TimeProvider>();
    private static IAuditLog Audit(IServiceProvider sp) => sp.GetRequiredService<IAuditLog>();
}
