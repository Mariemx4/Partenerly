using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Infrastructure;
using Partnerly.Web.Services;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
services.AddDbContext<PartnerlyDbContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("Partnerly")));
services.AddScoped<IPartnerlyData>(sp => sp.GetRequiredService<PartnerlyDbContext>());
services.AddIdentity<IdentityUser<Guid>, IdentityRole<Guid>>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.SignIn.RequireConfirmedEmail = true;
    options.Password.RequiredLength = 10;
}).AddEntityFrameworkStores<PartnerlyDbContext>().AddDefaultTokenProviders();
services.ConfigureApplicationCookie(options => options.LoginPath = "/Account/Login");
services.AddSingleton(TimeProvider.System);
services.AddScoped<PartnershipService>();
services.AddScoped<SampleCatalog>();
services.AddScoped<AccountMail>();
services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
    await db.Database.MigrateAsync();
    if (args is ["grant-moderator", var email])
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var user = await users.FindByEmailAsync(email);
        if (user is not { EmailConfirmed: true }) throw new InvalidOperationException("A confirmed account is required.");
        if (!await roles.RoleExistsAsync("Moderator"))
        {
            var created = await roles.CreateAsync(new IdentityRole<Guid>("Moderator"));
            if (!created.Succeeded) throw new InvalidOperationException("Could not create the moderation role.");
        }
        if (!await users.IsInRoleAsync(user, "Moderator") && !(await users.AddToRoleAsync(user, "Moderator")).Succeeded)
            throw new InvalidOperationException("Could not grant moderation access.");
        Console.WriteLine("Moderation access granted. Sign in again to refresh the session.");
        return;
    }
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Seed:Enabled"))
        await scope.ServiceProvider.GetRequiredService<SampleCatalog>().LoadAsync(
            Path.Combine(AppContext.BaseDirectory, "Seed", "catalog.json"), app.Configuration["Seed:Password"]!);
}
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Home/Error");
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.Run();
