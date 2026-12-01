using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Tests;

/// <summary>Static guarantees over every controller action, enforced by reflection.</summary>
public sealed class ControllerConventionTests
{
    private static readonly Type[] Controllers = typeof(Program).Assembly.GetTypes()
        .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract).ToArray();

    private static IEnumerable<MethodInfo> Actions(Type controller) => controller
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName && m.GetCustomAttribute<NonActionAttribute>() == null);

    private static bool Explicit(MemberInfo member) =>
        member.GetCustomAttributes<AllowAnonymousAttribute>(true).Any()
        || member.GetCustomAttributes<RequirePermissionAttribute>(true).Any()
        || member.GetCustomAttributes<RequireHomePermissionAttribute>(true).Any()
        || member.GetCustomAttributes<RequireWorkspaceAttribute>(true).Any()
        || member.GetCustomAttributes<RequirePlatformModeratorAttribute>(true).Any()
        || member.GetCustomAttributes<RequireSignedInAttribute>(true).Any();

    [Fact]
    public void Controllers_were_found()
    {
        Assert.True(Controllers.Length >= 12, string.Join(", ", Controllers.Select(c => c.Name)));
    }

    [Fact]
    public void Every_action_declares_a_permission_or_is_explicitly_public()
    {
        var missing = Controllers.SelectMany(c => Actions(c).Where(a => !Explicit(a) && !Explicit(c)).Select(a => $"{c.Name}.{a.Name}")).ToList();
        Assert.True(missing.Count == 0, "Actions without [RequirePermission]/[RequireWorkspace]/[RequirePlatformModerator]/[RequireSignedIn]/[AllowAnonymous]: "
            + string.Join(", ", missing));
    }

    [Fact]
    public void No_action_mixes_anonymous_access_with_a_permission()
    {
        foreach (var controller in Controllers)
        foreach (var action in Actions(controller))
        {
            var anonymous = action.GetCustomAttributes<AllowAnonymousAttribute>(true).Any() || controller.GetCustomAttributes<AllowAnonymousAttribute>(true).Any();
            var permission = action.GetCustomAttributes<RequirePermissionAttribute>(true).Any();
            Assert.False(anonymous && permission, $"{controller.Name}.{action.Name}");
        }
    }

    [Fact]
    public void Anonymous_controllers_do_not_hide_action_level_requirements()
    {
        // [AllowAnonymous] on a class silently overrides [Authorize]-based attributes on its actions (ASP0026).
        foreach (var controller in Controllers.Where(c => c.GetCustomAttributes<AllowAnonymousAttribute>(true).Any()))
        foreach (var action in Actions(controller))
            Assert.False(action.GetCustomAttributes<AuthorizeAttribute>(true).Any(), $"{controller.Name}.{action.Name}");
    }

    [Fact]
    public void Permission_attributes_use_known_codes()
    {
        var known = RoleCatalog.Permissions.Select(p => p.Code).ToHashSet();
        var used = Controllers.SelectMany(c => Actions(c).Cast<MemberInfo>().Append(c))
            .SelectMany(m => m.GetCustomAttributes<RequirePermissionAttribute>(true).Select(a => a.Permission)
                .Concat(m.GetCustomAttributes<RequireHomePermissionAttribute>(true).Select(a => a.Permission))).ToList();
        Assert.NotEmpty(used);
        Assert.All(used, code => Assert.Contains(code, known));
    }

    [Fact]
    public void State_changes_are_post_only()
    {
        // Every action that is not a plain page read must be [HttpPost]; reads are GET (explicit or default).
        var readNames = new HashSet<string> { "Index", "Details", "Create", "Profile", "Register", "Login", "Reset", "Forgot", "Resend",
            "Confirm", "AccessDenied", "Select", "Notifications", "Calendar", "Finance", "Error", "Status", "Accept", "Me",
            // V1 read-only pages: campaign edit form, a message thread, and the "coming in a later version" placeholders.
            // V2a: an authorized file download (audited, but it changes no business state).
            "Download",
            // V2b: invoice preview and payment proof download (read-only).
            "Invoice", "Proof",
            // V2b B4: public profile images and the email-change confirmation page (the change itself is a POST).
            "Image", "ConfirmEmail",
            // V4a D1: the two-factor code form and the authenticator QR page (creates the key only if none exists yet).
            "TwoFactor", "Authenticator",
            // V4b E1: legal documents and the account deletion confirmation page (the deletion itself is a POST).
            "Terms", "Privacy", "Delete", "Audit",
            // V4a D2: report form, moderation case page and staff-only evidence download (audited, read-only).
            "Report", "Case", "Evidence", "Proof",
            "Edit", "Thread", "Relationships", "Settings", "Future", "Clients", "Creators", "Reports", "Users", "Disputes", "Agencies" };
        foreach (var controller in Controllers)
        foreach (var action in Actions(controller))
        {
            var post = action.GetCustomAttributes<HttpPostAttribute>().Any();
            if (!post) Assert.True(readNames.Contains(action.Name), $"{controller.Name}.{action.Name} changes state without [HttpPost]?");
        }
    }

    [Fact]
    public void Controllers_never_take_the_database()
    {
        foreach (var controller in Controllers)
        foreach (var parameter in controller.GetConstructors().SelectMany(c => c.GetParameters()))
        {
            Assert.False(typeof(DbContext).IsAssignableFrom(parameter.ParameterType), $"{controller.Name} depends on {parameter.ParameterType.Name}");
            Assert.False(parameter.ParameterType.Name == "IPartnerlyData", $"{controller.Name} depends on IPartnerlyData");
        }
        Assert.False(typeof(Partnerly.Application.ActorContext).Assembly.GetType("Partnerly.Application.IPartnerlyData")!.IsPublic,
            "IPartnerlyData must stay internal to Application/Infrastructure.");
    }
}
