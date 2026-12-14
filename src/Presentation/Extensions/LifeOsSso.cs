using System.Net.Http.Json;
using System.Security.Claims;
using System.Threading.Channels;
using Application.Contracts;
using Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace API.Extensions;

public sealed class LifeOsSsoOptions
{
    public const string SectionName = "LifeOS";

    public bool Enabled { get; set; }
    public string Authority { get; set; } = string.Empty;
    public string PortalUrl { get; set; } = string.Empty;
    public string ClientId { get; set; } = "finplanner";
    public string ClientSecret { get; set; } = string.Empty;
    public bool RequireHttpsMetadata { get; set; } = true;
    public string CookieName { get; set; } = "LifeOS.Finance";
    public int CookieLifetimeHours { get; set; } = 4;
    public string CallbackPath { get; set; } = "/signin-lifeos";
    public string LoginPath { get; set; } = "/api/sso/login";
    public string SessionPath { get; set; } = "/api/sso/session";
    public string LogoutPath { get; set; } = "/api/sso/logout";
    public string DefaultReturnUrl { get; set; } = "/app/dashboard";
    public List<string> Scopes { get; set; } = ["openid", "profile", "email"];
}

public static class LifeOsSsoExtensions
{
    public const string PolicyScheme = "FinplannerAuth";
    public const string CookieScheme = "LifeOS.Finance";
    public const string OidcScheme = "LifeOS.OIDC";

    public static IServiceCollection AddLifeOsSso(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<LifeOsFeedbackChannel>();
        services.AddSingleton<ILifeOsFeedbackForwarder>(sp => sp.GetRequiredService<LifeOsFeedbackChannel>());
        services.AddHostedService<LifeOsFeedbackWorker>();

        var sso = configuration.GetSection(LifeOsSsoOptions.SectionName).Get<LifeOsSsoOptions>();
        if (sso is not { Enabled: true } || string.IsNullOrWhiteSpace(sso.Authority) || string.IsNullOrWhiteSpace(sso.ClientSecret))
            return services;

        services.AddHttpClient("LifeOSFeedback", client =>
        {
            client.BaseAddress = new Uri(sso.Authority.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(8);
        });

        services.Configure<LifeOsSsoOptions>(configuration.GetSection(LifeOsSsoOptions.SectionName));
        var lifetime = TimeSpan.FromHours(Math.Max(1, sso.CookieLifetimeHours));

        services.AddAuthentication(options =>
        {
            options.DefaultScheme = PolicyScheme;
            options.DefaultAuthenticateScheme = PolicyScheme;
            options.DefaultChallengeScheme = PolicyScheme;
        })
        .AddPolicyScheme(PolicyScheme, "JWT or LifeOS Cookie", options =>
        {
            options.ForwardDefaultSelector = context =>
            {
                var authHeader = context.Request.Headers.Authorization.ToString();
                if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    return JwtBearerDefaults.AuthenticationScheme;

                return CookieScheme;
            };
        })
        .AddCookie(CookieScheme, options =>
        {
            options.Cookie.Name = sso.CookieName;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = sso.RequireHttpsMetadata ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = lifetime;
            options.SlidingExpiration = false;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        })
        .AddOpenIdConnect(OidcScheme, options =>
        {
            options.Authority = sso.Authority.TrimEnd('/') + "/";
            options.RequireHttpsMetadata = sso.RequireHttpsMetadata;
            options.ClientId = sso.ClientId;
            options.ClientSecret = sso.ClientSecret;
            options.SignInScheme = CookieScheme;
            options.CallbackPath = sso.CallbackPath;
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            options.MapInboundClaims = false;
            options.SaveTokens = false;
            options.Scope.Clear();
            foreach (var scope in sso.Scopes.Where(s => !string.IsNullOrWhiteSpace(s)))
                options.Scope.Add(scope.Trim());
            options.NonceCookie.SecurePolicy = sso.RequireHttpsMetadata ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            options.NonceCookie.SameSite = SameSiteMode.Lax;
            options.CorrelationCookie.SecurePolicy = sso.RequireHttpsMetadata ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.Events.OnTicketReceived = CreateFinplannerSessionAsync;
            options.Events.OnRemoteFailure = context =>
            {
                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("Finplanner.LifeOsSso");
                logger.LogError(context.Failure, "LifeOS OIDC sign-in failed: {Message}", context.Failure?.Message);
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                var env = context.HttpContext.RequestServices.GetRequiredService<IHostEnvironment>();
                var detail = env.IsDevelopment() && !string.IsNullOrWhiteSpace(context.Failure?.Message)
                    ? $" ({context.Failure.Message})"
                    : string.Empty;
                return context.Response.WriteAsync($"LifeOS could not sign you in to Finplanner{detail}. Open LifeOS My Apps and try again.");
            };
        });

        return services;
    }

    public static WebApplication MapLifeOsSsoEndpoints(this WebApplication app)
    {
        var sso = app.Configuration.GetSection(LifeOsSsoOptions.SectionName).Get<LifeOsSsoOptions>();
        if (sso is not { Enabled: true } || string.IsNullOrWhiteSpace(sso.Authority) || string.IsNullOrWhiteSpace(sso.ClientSecret))
            return app;

        app.MapGet(sso.LoginPath, (string? returnUrl) =>
        {
            var safe = !string.IsNullOrWhiteSpace(returnUrl) &&
                       returnUrl.StartsWith('/') &&
                       !returnUrl.StartsWith("//") &&
                       !returnUrl.Contains('\\') &&
                       !returnUrl.Any(char.IsControl)
                ? returnUrl
                : sso.DefaultReturnUrl;

            return Results.Challenge(new AuthenticationProperties { RedirectUri = safe }, [OidcScheme]);
        }).AllowAnonymous();

        app.MapGet(sso.SessionPath, async (HttpContext context) =>
        {
            var authResult = await context.AuthenticateAsync(CookieScheme);
            if (!authResult.Succeeded || authResult.Principal is null)
                return Results.Unauthorized();

            var principal = authResult.Principal;
            var fallbackExp = DateTimeOffset.UtcNow.AddHours(Math.Max(1, sso.CookieLifetimeHours)).ToUnixTimeSeconds();
            return Results.Ok(new
            {
                id = principal.FindFirstValue(ClaimTypes.NameIdentifier),
                name = principal.Identity?.Name ?? "LifeOS User",
                email = principal.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
                exp = authResult.Properties?.ExpiresUtc?.ToUnixTimeSeconds() ?? fallbackExp,
                roles = principal.FindAll(ClaimTypes.Role).Select(r => r.Value)
            });
        }).RequireAuthorization();

        app.MapPost(sso.LogoutPath, async (HttpContext context, IAuthService auth) =>
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var sessionId = context.User.FindFirstValue("SessionId");
            if (!string.IsNullOrEmpty(userId) && !string.IsNullOrEmpty(sessionId))
            {
                await auth.RevokeSessionAsync(userId, sessionId, context.Connection.RemoteIpAddress?.ToString() ?? "loopback");
            }

            await context.SignOutAsync(CookieScheme);
            var portal = string.IsNullOrWhiteSpace(sso.PortalUrl) ? sso.Authority : sso.PortalUrl;
            return Results.Ok(new { redirectUrl = $"{portal.TrimEnd('/')}/apps" });
        }).AllowAnonymous();

        return app;
    }

    private static async Task CreateFinplannerSessionAsync(TicketReceivedContext context)
    {
        var services = context.HttpContext.RequestServices;
        var sso = services.GetRequiredService<IOptions<LifeOsSsoOptions>>().Value;
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var subject = context.Principal?.FindFirstValue("sub");
        var email = context.Principal?.FindFirstValue("email");
        var displayName = context.Principal?.FindFirstValue("name") ?? context.Principal?.FindFirstValue("preferred_username");

        ApplicationUser? user = null;
        if (subject is "lifeos-demo" or "lifeos-local-demo")
            user = await users.FindByNameAsync("demouser");

        if (user is null && !string.IsNullOrWhiteSpace(email))
            user = await users.FindByEmailAsync(email.Trim());

        if (user is null && !string.IsNullOrWhiteSpace(subject))
            user = await users.Users.FirstOrDefaultAsync(u => u.UserName == $"lifeos_{subject}");

        if (user is null && !string.IsNullOrWhiteSpace(subject))
        {
            var safeUserName = string.IsNullOrWhiteSpace(email) ? $"lifeos_{subject}" : email.Trim();
            user = new ApplicationUser
            {
                UserName = safeUserName,
                Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
                Name = string.IsNullOrWhiteSpace(displayName) ? "LifeOS User" : displayName.Trim(),
                EmailConfirmed = true,
                DateOfBirth = DateTime.SpecifyKind(new DateTime(1995, 1, 1), DateTimeKind.Utc)
            };
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
            {
                var errors = string.Join("; ", created.Errors.Select(e => e.Description));
                context.Fail($"Could not provision linked Finplanner account: {errors}");
                return;
            }
        }

        if (user is null || await users.IsLockedOutAsync(user))
        {
            context.Fail("The linked Finplanner account is unavailable.");
            return;
        }

        var ip = context.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "loopback";
        var auth = services.GetRequiredService<IAuthService>();
        var expires = DateTimeOffset.UtcNow.AddHours(Math.Max(1, sso.CookieLifetimeHours));
        var sessionId = await auth.CreateExternalSessionAsync(user.Id, ip, context.Request.Headers.UserAgent.ToString(), expires);
        if (sessionId is null)
        {
            context.Fail("Finplanner could not create a session.");
            return;
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.Name),
            new("SessionId", sessionId)
        };
        if (!string.IsNullOrWhiteSpace(user.Email))
            claims.Add(new Claim(ClaimTypes.Email, user.Email));
        claims.AddRange((await users.GetRolesAsync(user)).Select(role => new Claim(ClaimTypes.Role, role)));

        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieScheme));
        context.Properties!.IsPersistent = false;
        context.Properties.ExpiresUtc = expires;
    }
}

public interface ILifeOsFeedbackForwarder
{
    void NotifyPending();
}

internal sealed class LifeOsFeedbackChannel : ILifeOsFeedbackForwarder
{
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public ChannelReader<bool> Reader => _signal.Reader;

    public void NotifyPending() => _signal.Writer.TryWrite(true);
}

internal sealed class LifeOsFeedbackWorker(
    LifeOsFeedbackChannel channel,
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    IOptions<LifeOsSsoOptions> options,
    ILogger<LifeOsFeedbackWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DrainOutboxAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "LifeOS outbox drain cycle failed.");
            }

            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            delayCts.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                await channel.Reader.ReadAsync(delayCts.Token);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                // Periodic 15s poll elapsed
            }
        }
    }

    private async Task DrainOutboxAsync(CancellationToken ct)
    {
        var sso = options.Value;
        if (!sso.Enabled || string.IsNullOrWhiteSpace(sso.Authority) || string.IsNullOrWhiteSpace(sso.ClientSecret))
            return;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        var now = DateTime.UtcNow;
        var pending = await db.OutboxMessages
            .Where(m => m.EventType == "lifeos.feedback.bug" && m.ProcessedAt == null && m.NextAttemptAt <= now)
            .OrderBy(m => m.CreatedAt)
            .Take(20)
            .ToListAsync(ct);

        if (pending.Count == 0)
            return;

        var client = httpClientFactory.CreateClient("LifeOSFeedback");
        foreach (var msg in pending)
        {
            try
            {
                var evt = System.Text.Json.JsonSerializer.Deserialize<LifeOsBugPayload>(msg.PayloadJson);
                if (evt is null || string.IsNullOrWhiteSpace(evt.Title))
                {
                    msg.ProcessedAt = DateTime.UtcNow;
                    continue;
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, "api/feedback/ingest")
                {
                    Content = JsonContent.Create(new
                    {
                        appId = sso.ClientId,
                        title = evt.Title.Length > 160 ? evt.Title[..160] : evt.Title,
                        description = evt.Description.Length > 4000 ? evt.Description[..4000] : evt.Description,
                        category = string.IsNullOrWhiteSpace(evt.Category) ? "Bug" : evt.Category,
                        authorName = evt.AuthorName
                    })
                };
                request.Headers.Add("X-LifeOS-App-Id", sso.ClientId);
                request.Headers.Add("X-LifeOS-Client-Secret", sso.ClientSecret);

                using var response = await client.SendAsync(request, ct);
                if (response.IsSuccessStatusCode)
                {
                    msg.ProcessedAt = DateTime.UtcNow;
                    msg.LastError = null;
                }
                else
                {
                    ScheduleRetry(msg, $"HTTP {(int)response.StatusCode}");
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                ScheduleRetry(msg, ex.Message);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static void ScheduleRetry(OutboxMessage msg, string error)
    {
        msg.Attempts++;
        msg.LastError = error.Length > 500 ? error[..500] : error;
        var backoffSeconds = Math.Min(3600, (int)Math.Pow(2, Math.Min(10, msg.Attempts)) * 5);
        msg.NextAttemptAt = DateTime.UtcNow.AddSeconds(backoffSeconds);
    }

    private sealed record LifeOsBugPayload(string Title, string Description, string? Category, string? AuthorName);
}
