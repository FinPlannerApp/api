using API.Extensions;
using API.Middleware;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.CookiePolicy;
using Serilog;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, lc) => 
{
    lc.ReadFrom.Configuration(ctx.Configuration)
      .Enrich.FromLogContext();

    if (ctx.HostingEnvironment.IsDevelopment())
    {
        lc.WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}");
    }
    else
    {
        lc.WriteTo.Console(new CompactJsonFormatter());
    }

    lc.WriteTo.File("logs/app-.txt",
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30);
});

// --- Dependency Injection Setup ---
// This handles all service registrations (Application, Infrastructure, API)
builder.Services.AddPresentationLayerServices(builder.Configuration);
var lifeOs = LifeOsLocal.Configure(builder);
if (lifeOs is null)
    builder.Services.AddLifeOsSso(builder.Configuration);

// Add Memory Cache for Custom Rate Limiting
builder.Services.AddMemoryCache();

// Required for [ResponseCache(VaryByQueryKeys = ...)] on Blog published/paged
builder.Services.AddResponseCaching();

// Configure for Render.com reverse proxy (Cloudflare CDN + Render proxy)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;

    // Preferred: list the proxies/networks you actually sit behind (e.g. your VPS reverse proxy):
    //   "ForwardedHeaders": { "KnownProxies": ["10.0.0.5"], "KnownNetworks": ["10.0.0.0/8"], "ForwardLimit": 1 }
    // Only those hosts may set X-Forwarded-*; anyone else's headers are ignored (no IP spoofing).
    var fwdSection = builder.Configuration.GetSection("ForwardedHeaders");
    var knownProxies = fwdSection.GetSection("KnownProxies").Get<string[]>() ?? Array.Empty<string>();
    var knownNetworks = fwdSection.GetSection("KnownNetworks").Get<string[]>() ?? Array.Empty<string>();
    options.ForwardLimit = fwdSection.GetValue<int?>("ForwardLimit") ?? 2;

    if (knownProxies.Length > 0 || knownNetworks.Length > 0)
    {
        foreach (var p in knownProxies) options.KnownProxies.Add(System.Net.IPAddress.Parse(p));
        foreach (var n in knownNetworks) options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(n));
    }
    else
    {
        // Legacy fallback for PaaS hosts (Render + Cloudflare) whose proxy IPs change: trust any hop.
        // Less safe -- configure ForwardedHeaders:KnownProxies/KnownNetworks as soon as the proxy addresses are known.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
});

var app = builder.Build();

if (!app.Environment.IsDevelopment() &&
    !(builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").GetChildren().Any() ||
      builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").GetChildren().Any()))
{
    app.Logger.LogWarning("ForwardedHeaders:KnownProxies/KnownNetworks are not configured: X-Forwarded-For is trusted from any hop, so client IPs (and per-IP rate limits) can be spoofed. Set them to your proxy/Cloudflare ranges.");
}

app.UseSerilogRequestLogging();

// --- Middleware Pipeline ---
// 1. Forwarded Headers (Must be first to identify client IP)
if (lifeOs is null)
    app.UseForwardedHeaders();
else
{
    app.UseWebSockets();
    lifeOs.UseRoutes(app);
    app.UseRouting();
}

// 2. Global Exception Handler
app.UseMiddleware<ExceptionHandlingMiddleware>();

// 2.5 Response Compression
app.UseResponseCompression();

// 3. Health Checks (Liveness/Readiness)
app.MapGet("/healthz", () => Results.Ok("ok"));
// The version this deployment is running (set automatically from <VersionPrefix> by the release step).
app.MapGet("/api/version", () =>
{
    var info = typeof(Program).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
        .FirstOrDefault()?.InformationalVersion ?? "unknown";
    return Results.Ok(new { version = info.Split('+')[0] });
});
app.MapGet("/health/db", async (ApplicationDbContext db) =>
{
    return await db.Database.CanConnectAsync()
        ? Results.Ok("db-ok")
        : Results.Problem("db-fail", statusCode: 503);
}).RequireAuthorization(policy => policy.RequireRole("Admin"))
  .RequireRateLimiting("api");

// 4. Swagger
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// Serve static files from wwwroot (e.g. uploaded issue attachments)
app.UseStaticFiles(new StaticFileOptions
{
    // Uploaded files are user content: never let a browser sniff or execute them.
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        ctx.Context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; sandbox";
        ctx.Context.Response.Headers["Content-Disposition"] = "inline";
    }
});

app.UseCookiePolicy(new CookiePolicyOptions
{
    MinimumSameSitePolicy = SameSiteMode.Unspecified
});

// 5. CORS
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var seeder = services.GetRequiredService<Application.Services.TaxonomySeederService>();
        await seeder.SeedAsync();

        var challengeSeeder = services.GetRequiredService<Application.Services.ChallengeSeederService>();
        await challengeSeeder.SeedAsync();

        // Seed Admin role
        var roleManager = services.GetRequiredService<Microsoft.AspNetCore.Identity.RoleManager<Microsoft.AspNetCore.Identity.IdentityRole>>();
        if (!await roleManager.RoleExistsAsync("Admin"))
        {
            await roleManager.CreateAsync(new Microsoft.AspNetCore.Identity.IdentityRole("Admin"));
        }

        // Seed Demo User & demo data — ONLY when explicitly enabled (on by default in
        // Development, off everywhere else). The password comes from configuration and the
        // demo user is a normal user: it is NOT given the Admin role.
        var cfg = services.GetRequiredService<IConfiguration>();
        var seedDemo = cfg.GetValue<bool?>("Seed:DemoUser:Enabled") ?? app.Environment.IsDevelopment();
        var demoPassword = cfg["Seed:DemoUser:Password"];

        if (seedDemo && string.IsNullOrWhiteSpace(demoPassword))
        {
            if (app.Environment.IsDevelopment())
                demoPassword = "Password123!@#"; // local dev convenience only
            else
                services.GetRequiredService<ILogger<Program>>()
                    .LogWarning("Seed:DemoUser:Enabled is true but Seed:DemoUser:Password is not set. Skipping demo user.");
        }

        // A previously seeded demo account (public, known password) must never hold Admin in
        // production. Strip the role if it is still there; recover real admin via /api/admin/bootstrap.
        if (!app.Environment.IsDevelopment())
        {
            var um = services.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Domain.Entities.ApplicationUser>>();
            var existingDemo = await um.FindByNameAsync("demouser");
            if (existingDemo != null && await um.IsInRoleAsync(existingDemo, "Admin"))
            {
                await um.RemoveFromRoleAsync(existingDemo, "Admin");
                services.GetRequiredService<ILogger<Program>>()
                    .LogWarning("Removed the Admin role from the legacy 'demouser' account.");
            }
        }

        if (seedDemo && !string.IsNullOrWhiteSpace(demoPassword))
        {
            var userManager = services.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Domain.Entities.ApplicationUser>>();
            var demoUser = await userManager.FindByNameAsync("demouser");
            if (demoUser == null)
            {
                demoUser = new Domain.Entities.ApplicationUser
                {
                    Id = lifeOs?.LocalUserId ?? Guid.NewGuid().ToString(),
                    Name = "Demo Planner User",
                    UserName = "demouser",
                    Email = "demo@planner.local",
                    EmailConfirmed = true,
                    DateOfBirth = DateTime.SpecifyKind(new DateTime(1992, 1, 1), DateTimeKind.Utc)
                };
                var createResult = await userManager.CreateAsync(demoUser, demoPassword);
                if (!createResult.Succeeded) demoUser = null;
            }

            if (demoUser != null)
            {
                var dbContext = services.GetRequiredService<Application.Contracts.IApplicationDbContext>();
                var demoSeeder = new Application.Services.DemoDataSeederService(dbContext);
                await demoSeeder.SeedDemoDataAsync(demoUser.Id);
            }
        }
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "An error occurred while seeding the database.");
    }
}
if (lifeOs is null)
    app.UseCors("AllowSpecificOrigins");

app.UseResponseCaching();

// Security Headers
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");

    // Was: read the incoming request's own Origin/Host headers and
    // echo them into this response's CSP. Both are ordinary,
    // attacker-controllable values — reflecting request data into a
    // security header is worth avoiding on principle. Local-network
    // dev testing (the apparent original purpose) is preserved
    // instead via a broader-but-static connect-src, gated on the
    // environment rather than on anything the request itself
    // supplied.
    var devConnectSrc = app.Environment.IsDevelopment() ? " http:" : "";

    if (!app.Environment.IsDevelopment())
    {
        // The API serves JSON and images only: no scripts, frames or connections are ever needed.
        context.Response.Headers.Append("Content-Security-Policy",
            "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'");
        await next();
        return;
    }

    context.Response.Headers.Append("Content-Security-Policy", 
        $"default-src 'self' https://finplanner.ska97homelab.uk; " +
        $"script-src 'self' 'unsafe-eval' https://www.googletagmanager.com https://static.cloudflareinsights.com https://finplanner.ska97homelab.uk; " +
        $"style-src 'self' 'unsafe-inline' https://fonts.googleapis.com https://finplanner.ska97homelab.uk; " +
        $"img-src 'self' data: https:; " +
        $"font-src 'self' data: https://fonts.gstatic.com; " +
        $"connect-src 'self' https:{devConnectSrc} https://www.google-analytics.com https://www.googletagmanager.com https://cloudflareinsights.com https://finplanner.ska97homelab.uk; " +
        $"object-src 'none'; base-uri 'self';");

    await next();
});

app.UseAuthentication();
app.UseAuthorization();
// After authentication so the "api"/"bulk" policies can partition by the signed-in user (not just IP).
app.UseRateLimiter();
app.UseMiddleware<SessionValidationMiddleware>();
app.UseMiddleware<UpdateLastSeenMiddleware>();

app.MapControllers();
app.MapHub<API.Hubs.SplitHub>("/hubs/split", options => options.CloseOnAuthenticationExpiration = lifeOs is not null);
if (lifeOs is not null)
    lifeOs.MapRoutes(app);
else
    app.MapLifeOsSsoEndpoints();

app.Run();
