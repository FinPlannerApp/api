using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace API.Controllers;

[Route("api/[controller]")]
public class AuthController : BaseController
{
    private readonly IAuthService _authService;
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly int _refreshTokenDays;

    public AuthController(
        IAuthService authService,
        IConfiguration config,
        IHttpClientFactory httpClientFactory,
        Microsoft.Extensions.Options.IOptions<Application.JwtSettings> jwt)
    {
        _authService = authService;
        _config = config;
        _httpClientFactory = httpClientFactory;
        // One lifetime for both the token (server) and the cookie (browser), so they can never disagree.
        _refreshTokenDays = jwt.Value.RefreshTokenTTL > 0 ? jwt.Value.RefreshTokenTTL : 7;
    }

    private async Task<bool> VerifyCaptchaAsync(string? token)
    {
        var secret = _config["Turnstile:SecretKey"];
        if (string.IsNullOrWhiteSpace(secret)) return true; // not configured (local dev)
        if (string.IsNullOrWhiteSpace(token)) return false;

        try
        {
            var client = _httpClientFactory.CreateClient();
            using var content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("secret", secret),
                new KeyValuePair<string, string>("response", token)
            });
            var resp = await client.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", content);
            if (!resp.IsSuccessStatusCode) return false;
            var json = await resp.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            return json.TryGetProperty("success", out var ok) && ok.GetBoolean();
        }
        catch
        {
            return false;
        }
    }

    private void SetRefreshTokenCookie(string token)
    {
        var isLocalHttp = !Request.IsHttps &&
                          (Request.Host.Host == "localhost" || Request.Host.Host == "127.0.0.1" || Request.Host.Host.StartsWith("192.168."));

        Response.Cookies.Append("refreshToken", token, new CookieOptions
        {
            HttpOnly = true,
            Secure = !isLocalHttp,
            SameSite = isLocalHttp ? SameSiteMode.Lax : SameSiteMode.None,
            Expires = DateTimeOffset.UtcNow.AddDays(_refreshTokenDays),
            Path = "/"
        });
    }

    private string? GetRefreshTokenFromCookie()
    {
        return Request.Cookies.TryGetValue("refreshToken", out var token) ? token : null;
    }

    private string GetIpAddress()
    {
        return API.Extensions.HttpContextExtensions.GetClientIp(HttpContext);
    }

    private const string DeviceCookieName = "deviceId";

    /// <summary>
    /// The server-issued id of this browser/app. Random, HttpOnly, long-lived; it is created on first
    /// contact and a session's refresh token only works together with it. Clearing it just makes the
    /// browser a "new device" again, it can never make one device look like another.
    /// </summary>
    private string EnsureDeviceId()
    {
        if (Request.Cookies.TryGetValue(DeviceCookieName, out var existing) &&
            Guid.TryParseExact(existing, "N", out _))
            return existing;

        // No cookie (iOS Safari / home-screen apps often drop cross-site cookies): fall back to the install id the app
        // keeps in its own storage, so the same install is not counted as a new device on every sign-in.
        var fromHeader = Request.Headers["X-Device-Id"].ToString();
        var id = fromHeader.Length == 32 && Guid.TryParseExact(fromHeader, "N", out _)
            ? fromHeader.ToLowerInvariant()
            : Guid.NewGuid().ToString("N");
        var isLocalHttp = !Request.IsHttps &&
                          (Request.Host.Host == "localhost" || Request.Host.Host == "127.0.0.1" || Request.Host.Host.StartsWith("192.168."));
        Response.Cookies.Append(DeviceCookieName, id, new CookieOptions
        {
            HttpOnly = true,
            Secure = !isLocalHttp,
            SameSite = isLocalHttp ? SameSiteMode.Lax : SameSiteMode.None,
            Expires = DateTimeOffset.UtcNow.AddDays(400), // browsers cap cookie life at about 400 days
            Path = "/"
        });
        return id;
    }

    private string? CurrentSessionId => User.FindFirst("SessionId")?.Value;

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Register([FromBody] RegisterUserDto dto)
    {
        var result = await _authService.InitiateRegistrationAsync(dto);
        return HandleResult(result);
    }

    [HttpPost("verify-registration")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> VerifyRegistration([FromBody] VerifyRegistrationDto dto)
    {
        var result = await _authService.CompleteRegistrationAsync(dto);
        return HandleResult(result);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginUserDto dto)
    {
        var userAgent = Request.Headers["User-Agent"].ToString();
        var result = await _authService.LoginAsync(dto, GetIpAddress(), userAgent, EnsureDeviceId());

        if (result.IsSuccess)
        {
            SetRefreshTokenCookie(result.Value.RefreshToken!);
            // Return RefreshToken in the response body as fallback for iOS PWA / cross-site environments
            // where cookies are dropped on process termination.
        }

        return HandleResult(result);
    }

    [HttpPost("refresh")]
    [API.Filters.CookieCsrfGuard]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenDto? dto = null)
    {
        var token = (!string.IsNullOrWhiteSpace(dto?.RefreshToken) ? dto.RefreshToken : null) ?? GetRefreshTokenFromCookie();
        if (string.IsNullOrEmpty(token))
            return HandleResult(Result.Failure<LoginResponseDto>(new Error("Auth.NoToken", "No refresh token present.")));

        var result = await _authService.RefreshTokenAsync(token, GetIpAddress(), EnsureDeviceId());

        if (result.IsSuccess)
        {
            SetRefreshTokenCookie(result.Value.RefreshToken!);
            // Return RefreshToken in the response body as fallback for iOS PWA / cross-site environments
            // where cookies are dropped on process termination.
        }

        return HandleResult(result);
    }

    [HttpPost("logout")]
    [API.Filters.CookieCsrfGuard]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Logout([FromBody] RefreshTokenDto? dto = null)
    {
        var token = (!string.IsNullOrWhiteSpace(dto?.RefreshToken) ? dto.RefreshToken : null) ?? GetRefreshTokenFromCookie();
        var result = token != null
            ? await _authService.LogoutAsync(token, GetIpAddress())
            : Result.Success(true);

        var isLocalHttp = !Request.IsHttps &&
                          (Request.Host.Host == "localhost" || Request.Host.Host == "127.0.0.1" || Request.Host.Host.StartsWith("192.168."));

        Response.Cookies.Delete("refreshToken", new CookieOptions
        {
            Path = "/",
            Secure = !isLocalHttp,
            SameSite = isLocalHttp ? SameSiteMode.Lax : SameSiteMode.None
        });

        return HandleResult(result);
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto dto)
    {
        var result = await _authService.ForgotPasswordAsync(dto.Email);
        return HandleResult(result);
    }

    [HttpPost("verify-otp")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpDto dto)
    {
        var result = await _authService.VerifyOtpAsync(dto);
        return HandleResult(result);
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
    {
        var result = await _authService.ResetPasswordAsync(dto);
        return HandleResult(result);
    }

    [HttpPost("check-email")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> CheckEmail([FromBody] CheckEmailDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Email)) return BadRequest("Email is required.");
        if (!await VerifyCaptchaAsync(dto.CaptchaToken))
            return BadRequest("CAPTCHA verification failed.");
        var result = await _authService.CheckEmailAsync(dto.Email);
        return HandleResult(result);
    }

    [HttpPost("check-username")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> CheckUserName([FromBody] CheckUsernameDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Username)) return BadRequest("Username is required.");
        if (!await VerifyCaptchaAsync(dto.CaptchaToken))
            return BadRequest("CAPTCHA verification failed.");
        var result = await _authService.CheckUserNameAsync(dto.Username);
        return HandleResult(result);
    }

    // ── Signed-in devices ───────────────────────────────────────────────────────────

    [HttpGet("sessions")]
    [Authorize]
    public async Task<IActionResult> GetSessions()
    {
        var result = await _authService.GetSessionsAsync(UserId, CurrentSessionId);
        return HandleResult(result);
    }

    [HttpDelete("sessions/{sessionId}")]
    [Authorize]
    public async Task<IActionResult> RevokeSession(string sessionId)
    {
        var result = await _authService.RevokeSessionAsync(UserId, sessionId, GetIpAddress());
        return HandleResult(result);
    }

    [HttpPost("sessions/revoke-others")]
    [Authorize]
    public async Task<IActionResult> RevokeOtherSessions()
    {
        var result = await _authService.RevokeOtherSessionsAsync(UserId, CurrentSessionId, GetIpAddress());
        return HandleResult(result);
    }

    [HttpGet("profile")]
    [Authorize]
    public async Task<IActionResult> GetProfile()
        => HandleResult(await _authService.GetProfileAsync(UserId!));

    [HttpPost("update-profile")]
    [Authorize]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileDto dto)
    {
        var result = await _authService.UpdateProfileAsync(UserId!, dto);
        return HandleResult(result);
    }

    // ── Passcode, TOTP & Step-Up Verification ─────────────────────────────────────────

    [HttpGet("security-status")]
    [Authorize]
    public async Task<IActionResult> GetSecurityStatus()
        => HandleResultWithETag(await _authService.GetSecurityStatusAsync(UserId!));

    [HttpPost("passcode")]
    [Authorize]
    public async Task<IActionResult> SetPasscode([FromBody] SetPasscodeDto dto)
        => HandleResult(await _authService.SetPasscodeAsync(UserId!, dto));

    [HttpPost("passcode/remove")]
    [Authorize]
    public async Task<IActionResult> RemovePasscode([FromBody] VerifyPasswordDto dto)
        => HandleResult(await _authService.RemovePasscodeAsync(UserId!, dto.CurrentPassword));

    [HttpPost("totp/setup")]
    [Authorize]
    public async Task<IActionResult> SetupTotp()
        => HandleResult(await _authService.SetupTotpAsync(UserId!));

    [HttpPost("totp/enable")]
    [Authorize]
    public async Task<IActionResult> EnableTotp([FromBody] VerifyCodeDto dto)
        => HandleResult(await _authService.EnableTotpAsync(UserId!, dto.Code));

    [HttpPost("totp/disable")]
    [Authorize]
    public async Task<IActionResult> DisableTotp([FromBody] VerifyPasswordDto dto)
        => HandleResult(await _authService.DisableTotpAsync(UserId!, dto.CurrentPassword));

    [HttpPost("step-up/verify")]
    [Authorize]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> VerifyStepUp([FromBody] StepUpVerifyDto dto)
        => HandleResult(await _authService.VerifyStepUpAsync(UserId!, dto));

    [HttpPost("seen-release")]
    [Authorize]
    public async Task<IActionResult> MarkReleaseSeen([FromBody] MarkReleaseSeenDto dto)
        => HandleResult(await _authService.MarkReleaseSeenAsync(UserId!, dto.ReleaseId));

    [HttpPost("security-prompt/dismiss")]
    [Authorize]
    public async Task<IActionResult> DismissSecurityPrompt()
        => HandleResult(await _authService.DismissSecurityPromptAsync(UserId!));
}
