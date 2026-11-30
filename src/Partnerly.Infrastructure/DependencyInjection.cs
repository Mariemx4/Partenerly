using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;

namespace Partnerly.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPartnerlyInfrastructure(this IServiceCollection services, string? connectionString) =>
        services.AddPartnerlyInfrastructure(_ => connectionString);

    /// <summary>Reads the connection string when the context is first built, so hosts and tests can override configuration late.</summary>
    public static IServiceCollection AddPartnerlyInfrastructure(this IServiceCollection services, Func<IServiceProvider, string?> connectionString)
    {
        services.AddDbContext<PartnerlyDbContext>((sp, options) => options.UseNpgsql(connectionString(sp)));
        services.AddScoped<IPartnerlyData>(sp => sp.GetRequiredService<PartnerlyDbContext>());
        services.AddScoped<SampleCatalog>();
        services.AddScoped<AccountRegistration>();
        services.AddScoped<IStaffAccountSecurity, StaffAccountSecurity>();
        return services;
    }

    /// <summary>Private upload storage on a local volume (outside wwwroot).</summary>
    public static IServiceCollection AddPartnerlyFileStore(this IServiceCollection services, string root)
    {
        services.AddSingleton<IFileStore>(new LocalFileStore(root));
        return services;
    }
}
