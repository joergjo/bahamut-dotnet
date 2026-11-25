using System.Security.Claims;
using Bahamut.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Bahamut.Web;

/// <summary>
/// The demo sign-in (increment 29, decision 0020): pick a person from <see cref="Staff.ControlRoom"/>, no password, a cookie.
/// Every page but the sign-in page needs a signed-in person; the control room records them on every decision and command.
/// In production the mine's identity provider signs people in instead (OpenID Connect), with the same role claims.
/// </summary>
public static class SignIn
{
    public const string Path = "/sign-in";
    public const string Endpoint = "/account/sign-in";

    /// <summary>The person a principal stands for; null if not signed in or no longer on the staff list.</summary>
    public static StaffMember? Person(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true ? Staff.ById(user.FindFirstValue(ClaimTypes.NameIdentifier)) : null;
    }

    public static void AddDemoSignIn(this IServiceCollection services)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = Path;
                options.Cookie.Name = "bahamut-person";
                options.ExpireTimeSpan = TimeSpan.FromHours(12);
            });

        // Every page needs a person; the sign-in page and the static files say otherwise.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        services.AddCascadingAuthenticationState();
    }

    /// <summary>The form post that signs a person in, and returns to where they came from.</summary>
    public static void MapDemoSignIn(this IEndpointRouteBuilder app)
    {
        app.MapPost(Endpoint, async (HttpContext context) =>
        {
            var form = await context.Request.ReadFormAsync();
            if (Staff.ById(form["person"]) is not { } person)
            {
                return Results.Redirect(Path);
            }

            Claim[] claims =
            [
                new(ClaimTypes.NameIdentifier, person.Id),
                new(ClaimTypes.Name, person.Name),
                new(ClaimTypes.Role, person.Role),
            ];
            await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
            var returnUrl = form["returnUrl"].ToString();
            return Results.LocalRedirect(returnUrl is { Length: > 0 } && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal) ? returnUrl : "/");
        }).AllowAnonymous().WithMetadata(new Microsoft.AspNetCore.Antiforgery.RequireAntiforgeryTokenAttribute());
    }
}
