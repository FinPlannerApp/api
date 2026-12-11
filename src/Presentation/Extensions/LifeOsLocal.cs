using System.Security.Claims;
using Application.Contracts;
using Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.FileProviders;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace API.Extensions;

internal sealed class LifeOsLocal
{
    private const string CookieScheme = "LifeOS.Finance";
    private const string OidcScheme = "LifeOS.OIDC";
    private const string PortalOrigin = "http://localhost:5150";
    private const string BrowserHeader = "X-LifeOS-Request";
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(4);

    private static readonly HashSet<string> PublicPages = new(StringComparer.Ordinal)
    {
        "", "/features", "/security", "/roadmap", "/insights", "/about"
    };

    private static readonly HashSet<string> LegacyAuthPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/auth/login", "/api/auth/register", "/api/auth/verify-registration", "/api/auth/refresh", "/api/auth/logout",
        "/api/auth/forgot-password", "/api/auth/verify-otp", "/api/auth/reset-password", "/api/auth/update-profile",
        "/api/auth/check-email", "/api/auth/check-username"
    };

    public required string LocalUserId { get; init; }
    public required string ClientSecret { get; init; }
    public bool Combined { get; init; }
    public required string PortalAssets { get; init; }
    public required string FinanceAssets { get; init; }

    public static LifeOsLocal? Configure(WebApplicationBuilder builder)
    {
        if (!builder.Configuration.GetValue<bool>("LifeOS:Enabled"))
            return null;

        if (!builder.Environment.IsDevelopment())
            throw new InvalidOperationException("The local LifeOS integration can only run in Development.");

        var database = new Npgsql.NpgsqlConnectionStringBuilder(builder.Configuration.GetConnectionString("DefaultConnection"));
        if (database.Host != "127.0.0.1" || database.Database != "lifeos_finance")
            throw new InvalidOperationException("LifeOS local mode requires the isolated lifeos_finance database on 127.0.0.1.");

        var settings = builder.Configuration.GetSection("LifeOS").Get<LifeOsLocal>()
            ?? throw new InvalidOperationException("Configure LifeOS settings.");
        if (string.IsNullOrWhiteSpace(settings.ClientSecret) || string.IsNullOrWhiteSpace(settings.LocalUserId) ||
            !File.Exists(Path.Combine(settings.PortalAssets, "index.html")) ||
            !File.Exists(Path.Combine(settings.FinanceAssets, "index.html")))
            throw new InvalidOperationException("LifeOS requires a client secret, mapped user ID, and both Angular builds.");

        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(5150));
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = CookieScheme;
            options.DefaultChallengeScheme = CookieScheme;
        })
        .AddCookie(CookieScheme, options =>
        {
            options.Cookie.Name = CookieScheme;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = Lifetime;
            options.SlidingExpiration = false;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = 401;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = 403;
                return Task.CompletedTask;
            };
        })
        .AddOpenIdConnect(OidcScheme, options =>
        {
            options.Authority = settings.Combined ? "http://127.0.0.1:5152/" : "http://127.0.0.1:5151/";
            options.RequireHttpsMetadata = false;
            options.ClientId = settings.Combined ? "finplanner-local-stack" : "finplanner";
            options.ClientSecret = settings.ClientSecret;
            options.SignInScheme = CookieScheme;
            options.CallbackPath = "/signin-lifeos";
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            options.MapInboundClaims = false;
            options.SaveTokens = false;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.NonceCookie.SameSite = SameSiteMode.Lax;
            options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.Events.OnTicketReceived = settings.CreateSessionAsync;
            options.Events.OnRemoteFailure = context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = 401;
                return context.Response.WriteAsync("LifeOS could not sign you in to Finplanner. Open My Apps to try again.");
            };
        });
        return settings;
    }

    private async Task CreateSessionAsync(TicketReceivedContext context)
    {
        var services = context.HttpContext.RequestServices;
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var subject = context.Principal?.FindFirstValue("sub");
        var isDemo = subject == "lifeos-local-demo";
        var user = isDemo
            ? await users.FindByIdAsync(LocalUserId)
            : await ResolveLocalAccountAsync(services, users, context.Principal, subject);
        if (user is null || await users.IsLockedOutAsync(user) || (isDemo && !user.EmailConfirmed))
        {
            context.Fail("The linked Finplanner account is unavailable.");
            return;
        }

        var previous = await context.HttpContext.AuthenticateAsync(CookieScheme);
        var previousSession = previous.Principal?.FindFirstValue("SessionId");
        var ip = context.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "loopback";
        var auth = services.GetRequiredService<IAuthService>();
        if (previousSession is not null && previous.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) == user.Id)
        {
            var revoked = await auth.RevokeSessionAsync(user.Id, previousSession, ip);
            if (revoked.IsFailure && revoked.Error.Code != "Session.NotFound")
            {
                context.Fail("Finplanner could not replace the previous session.");
                return;
            }
        }

        var expires = DateTimeOffset.UtcNow.Add(Lifetime);
        var sessionId = await auth.CreateExternalSessionAsync(user.Id, ip, context.Request.Headers.UserAgent.ToString(), expires);
        if (sessionId is null)
        {
            context.Fail("Finplanner could not create a session.");
            return;
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, isDemo ? user.UserName! : user.Name),
            new("SessionId", sessionId)
        };
        if (user.EmailConfirmed && !string.IsNullOrWhiteSpace(user.Email))
            claims.Add(new Claim(ClaimTypes.Email, user.Email));
        claims.AddRange((await users.GetRolesAsync(user)).Select(role => new Claim(ClaimTypes.Role, role)));
        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieScheme));
        context.Properties!.ExpiresUtc = expires;
    }

    private async Task<ApplicationUser?> ResolveLocalAccountAsync(IServiceProvider services, UserManager<ApplicationUser> users,
        ClaimsPrincipal? principal, string? subject)
    {
        const string prefix = "lifeos-user-";
        if (!Combined || subject is null || !subject.StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(subject[prefix.Length..], "N", out var accountId))
            return null;

        // Derive a local-only ID from the verified subject. A username or email cannot claim an existing profile.
        var userId = $"lifeos-finance-{accountId:N}";
        var account = await users.FindByIdAsync(userId);
        if (account is null)
        {
            // Isolate a possible concurrent first sign-in so a failed insert does not contaminate the request context.
            await using var scope = services.CreateAsyncScope();
            var provisioner = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var profile = new ApplicationUser
            {
                Id = userId,
                UserName = userId,
                Name = principal?.FindFirstValue("preferred_username") ?? "LifeOS member",
                DateOfBirth = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc)
            };
            try
            {
                if (!(await provisioner.CreateAsync(profile)).Succeeded)
                    return null;
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                   { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Another sign-in created the same subject. Reuse that profile below.
            }
            account = await users.FindByIdAsync(userId);
        }

        return account is { PasswordHash: null } && account.UserName == userId ? account : null;
    }

    public void UseRoutes(WebApplication app)
    {
        app.UsePathBase("/finance");
        app.UseStaticFiles(new StaticFileOptions
        {
            RequestPath = "/portal-assets",
            FileProvider = new PhysicalFileProvider(PortalAssets)
        });
        app.Use(async (context, next) =>
        {
            if (context.Request.Host != new HostString("localhost", 5150))
            {
                context.Response.StatusCode = 400;
                return;
            }

            var request = context.Request;
            var path = request.Path.Value ?? "";
            if (!request.PathBase.HasValue)
            {
                if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) && PublicPages.Contains(path.TrimEnd('/')))
                    await WritePortalAsync(context);
                else if (path == "/apps")
                    await next();
                else
                    context.Response.StatusCode = 404;
                return;
            }

            if (HttpMethods.IsGet(request.Method) && path is "" or "/")
            {
                context.Response.Redirect("/finance/app/dashboard");
                return;
            }
            if (HttpMethods.IsGet(request.Method) && path is "/login" or "/register" or "/forgot-password" or "/reset-password")
            {
                context.Response.Redirect("/finance/sso/login");
                return;
            }
            if (LegacyAuthPaths.Contains(path.TrimEnd('/')))
            {
                context.Response.StatusCode = 404;
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            var sameOrigin = string.Equals(request.Headers.Origin.ToString(), PortalOrigin, StringComparison.Ordinal);
            var safeMethod = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method);
            // Cookie-authenticated API writes and browser WebSockets are restricted to this origin.
            if ((!safeMethod && (!sameOrigin || request.Headers[BrowserHeader] != "1" && !request.Path.StartsWithSegments("/hubs"))) ||
                (context.WebSockets.IsWebSocketRequest && !sameOrigin))
            {
                context.Response.StatusCode = 403;
                return;
            }
            await next();
        });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(FinanceAssets) });
    }

    public void MapRoutes(WebApplication app)
    {
        app.MapGet("/apps", async (HttpContext context) =>
        {
            if (context.User.Identity?.IsAuthenticated == true)
                await WritePortalAsync(context);
            else
                // PathBase on the challenge sets the registered /finance/signin-lifeos callback.
                context.Response.Redirect("/finance/sso/login?returnUrl=%2Fapps");
        });
        app.MapGet("/sso/login", (string? returnUrl) =>
        {
            var safe = returnUrl == "/apps" ||
                (returnUrl is not null && (returnUrl == "/finance/app" || returnUrl.StartsWith("/finance/app/", StringComparison.Ordinal)) &&
                 !returnUrl.Contains('\\') && !returnUrl.Any(char.IsControl));
            return Results.Challenge(new AuthenticationProperties
            {
                RedirectUri = safe ? returnUrl : "/finance/app/dashboard"
            }, [OidcScheme]);
        });
        app.MapGet("/sso/session", async (HttpContext context) =>
        {
            var session = await context.AuthenticateAsync(CookieScheme);
            return Results.Ok(new
            {
                id = context.User.FindFirstValue(ClaimTypes.NameIdentifier),
                name = context.User.Identity!.Name,
                email = context.User.FindFirstValue(ClaimTypes.Email),
                exp = session.Properties!.ExpiresUtc!.Value.ToUnixTimeSeconds(),
                roles = context.User.FindAll(ClaimTypes.Role).Select(role => role.Value)
            });
        }).RequireAuthorization();
        app.MapPost("/sso/logout", async (HttpContext context, IAuthService auth) =>
        {
            var user = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var session = context.User.FindFirstValue("SessionId");
            if (user is not null && session is not null)
            {
                var revoked = await auth.RevokeSessionAsync(user, session, context.Connection.RemoteIpAddress?.ToString() ?? "loopback");
                if (revoked.IsFailure && revoked.Error.Code is not ("Session.NotFound" or "User.NotFound"))
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            await context.SignOutAsync(CookieScheme);
            return Results.NoContent();
        });
        app.MapFallback(async context =>
        {
            if (context.Request.PathBase != "/finance" ||
                context.Request.Path.StartsWithSegments("/api") ||
                context.Request.Path.StartsWithSegments("/sso") ||
                context.Request.Path.StartsWithSegments("/hubs"))
            {
                context.Response.StatusCode = 404;
                return;
            }
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(Path.Combine(FinanceAssets, "index.html"));
        });
    }

    private Task WritePortalAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.SendFileAsync(Path.Combine(PortalAssets, "index.html"));
    }
}
