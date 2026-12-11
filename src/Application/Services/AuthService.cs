using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Auth;
using Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using StackExchange.Redis;

namespace Application.Services;

public class AuthService : IAuthService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly JwtSettings _jwtSettings;
    private readonly ILogger<AuthService> _logger;
    // Lazy: the Redis connection is opened on the first OTP request, not for every login.
    private readonly Lazy<IConnectionMultiplexer> _redis;
    private readonly IEmailService _emailService;
    private readonly SessionSecuritySettings _sessionSettings;
    private readonly IMemoryCache? _memoryCache;
    private readonly CacheSettings _cacheSettings;

    public AuthService(UserManager<ApplicationUser> userManager, IOptions<JwtSettings> jwtOptions, ILogger<AuthService> logger, Lazy<IConnectionMultiplexer> redis, IEmailService emailService, IOptions<SessionSecuritySettings> sessionOptions, IMemoryCache? memoryCache = null, IOptions<CacheSettings>? cacheOptions = null)
    {
        _userManager = userManager;
        _jwtSettings = jwtOptions.Value;
        _sessionSettings = sessionOptions.Value;
        _logger = logger;
        _redis = redis;
        _emailService = emailService;
        _memoryCache = memoryCache;
        _cacheSettings = cacheOptions?.Value ?? new CacheSettings();
    }

    private void EvictSessionCache(string userId, string? sessionId)
    {
        if (_memoryCache is not null && !string.IsNullOrEmpty(sessionId))
            _memoryCache.Remove($"session-live:{userId}:{sessionId}");
    }

    private void EvictSecurityStatusCache(string userId)
        => _memoryCache?.Remove($"sec-status:{userId}");

    // ── OTP storage: only a keyed hash of each code is ever kept in Redis ─────────────
    // A Redis dump, log or support screenshot can no longer reveal a live code. The hash is an
    // HMAC (server secret + purpose + email + code), so it can't be precomputed or reused across
    // purposes. Comparison is constant-time.
    private string HashOtp(string purpose, string email, string otp)
    {
        // Derived sub-key: the OTP MAC never uses the raw JWT signing key.
        var otpKey = SHA256.HashData(Encoding.UTF8.GetBytes("finplanner-otp-v1|" + _jwtSettings.Key));
        using var hmac = new HMACSHA256(otpKey);
        var payload = $"{purpose}|{email.Trim().ToLowerInvariant()}|{otp}";
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
    }

    private static bool HashesEqual(string a, string b)
        => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public async Task<Result<string>> InitiateRegistrationAsync(RegisterUserDto dto)
    {
        // Check if email already exists
        var existingUser = await _userManager.FindByEmailAsync(dto.Email);
        if (existingUser != null)
            return Result.Failure<string>(new Error("Auth.EmailTaken", "An account with this email already exists."));

        // Check if username already exists
        var existingUsername = await _userManager.FindByNameAsync(dto.UserName);
        if (existingUsername != null)
            return Result.Failure<string>(new Error("Auth.UsernameTaken", "This username is already taken."));

        // The FluentValidation rules for this DTO never run (registration is not a MediatR request),
        // so the basics are enforced here: bounded lengths and a sane username.
        if (string.IsNullOrWhiteSpace(dto.Name) || dto.Name.Length > 100)
            return Result.Failure<string>(new Error("Auth.InvalidName", "Name is required (100 characters at most)."));
        if (dto.Email.Length > 254)
            return Result.Failure<string>(new Error("Auth.InvalidEmail", "Email is too long."));
        if (dto.UserName.Length < 3 || dto.UserName.Length > 50 ||
            !System.Text.RegularExpressions.Regex.IsMatch(dto.UserName, "^[A-Za-z0-9._@-]+$"))
            return Result.Failure<string>(new Error("Auth.InvalidUserName", "Username must be 3-50 characters: letters, numbers, . _ - @ only."));
        if (dto.DateOfBirth.Year < 1900 || dto.DateOfBirth > DateTime.UtcNow)
            return Result.Failure<string>(new Error("Auth.InvalidDob", "Please enter a valid date of birth."));

        // Check the password against the Identity rules NOW, so a weak password is rejected before an
        // email is sent (it used to fail only after the user had entered the code).
        var probeUser = new ApplicationUser { Name = dto.Name, UserName = dto.UserName, Email = dto.Email };
        foreach (var validator in _userManager.PasswordValidators)
        {
            var check = await validator.ValidateAsync(_userManager, probeUser, dto.Password);
            if (!check.Succeeded)
                return Result.Failure<string>(new Error("Auth.WeakPassword", string.Join(" ", check.Errors.Select(e => e.Description))));
        }

        var db = _redis.Value.GetDatabase();

        // One verification email per address per 45 s: stops the endpoint being used to mail-bomb
        // a stranger (the email carries a name the requester chose).
        var coolKey = $"reg-cool:{dto.Email.Trim().ToLowerInvariant()}";
        if (!await db.StringSetAsync(coolKey, "1", TimeSpan.FromSeconds(45), When.NotExists))
            return Result.Failure<string>(new Error("Auth.TooSoon", "A code was just sent. Please wait a moment before asking for another."));

        // Generate OTP
        var otp = RandomNumberGenerator.GetInt32(100000, 999999).ToString();

        // Store pending registration data + OTP in Redis (10 min TTL). The password is stored only as
        // a hash, never in plaintext, so a Redis dump or log cannot reveal it.
        var pending = new RegisterUserDto
        {
            Name = dto.Name,
            DateOfBirth = dto.DateOfBirth,
            Email = dto.Email,
            UserName = dto.UserName,
            Password = "hash:" + _userManager.PasswordHasher.HashPassword(probeUser, dto.Password)
        };
        var registrationData = System.Text.Json.JsonSerializer.Serialize(pending);
        await db.StringSetAsync($"reg:{dto.Email}", registrationData, TimeSpan.FromMinutes(10));
        await db.StringSetAsync($"reg-otp:{dto.Email}", HashOtp("reg", dto.Email, otp), TimeSpan.FromMinutes(10));

        // Send OTP email
        var htmlBody = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
    <style>
        @import url('https://fonts.googleapis.com/css2?family=Outfit:wght@300;400;500;600;700&display=swap');
        body {{ margin: 0; padding: 0; font-family: 'Outfit', 'Segoe UI', Arial, sans-serif; background: linear-gradient(135deg, #0a0a0f, #111827, #0a0a0f); }}
        .wrapper {{ min-height: 100vh; padding: 40px 20px; background: linear-gradient(135deg, #0a0a0f 0%, #111827 50%, #0a0a0f 100%); }}
        .container {{ max-width: 520px; margin: 0 auto; }}
        .header {{ text-align: center; padding: 30px 0 20px; }}
        .header-icon {{ display: inline-block; width: 48px; height: 48px; background: linear-gradient(135deg, #059669, #0284c7); border-radius: 14px; line-height: 48px; font-size: 24px; margin-bottom: 12px; }}
        .header h1 {{ margin: 0; font-size: 22px; font-weight: 700; background: linear-gradient(135deg, #10b981, #38bdf8); -webkit-background-clip: text; -webkit-text-fill-color: transparent; background-clip: text; }}
        .card {{ background: rgba(255, 255, 255, 0.05); border: 1px solid rgba(255, 255, 255, 0.08); border-radius: 20px; padding: 36px 32px; }}
        .card p {{ color: #a1a1aa; font-size: 15px; line-height: 1.7; margin: 0 0 20px; }}
        .card p strong {{ color: #f4f4f5; }}
        .otp-container {{ text-align: center; margin: 28px 0; }}
        .otp-box {{ display: inline-block; background: linear-gradient(135deg, rgba(5, 150, 105, 0.15), rgba(2, 132, 199, 0.15)); border: 2px solid rgba(16, 185, 129, 0.3); border-radius: 16px; padding: 20px 40px; font-size: 38px; font-weight: 700; color: #10b981; letter-spacing: 8px; font-family: 'Outfit', monospace; }}
        .warning {{ background: rgba(251, 191, 36, 0.08); border: 1px solid rgba(251, 191, 36, 0.15); border-radius: 12px; padding: 14px 18px; margin-top: 24px; }}
        .warning p {{ color: #fbbf24; font-size: 13px; margin: 0; }}
        .footer {{ text-align: center; padding: 24px 0; }}
        .footer p {{ color: #52525b; font-size: 12px; margin: 0; }}
    </style>
</head>
<body>
    <div class='wrapper'>
        <div class='container'>
            <div class='header'>
                <div class='header-icon'>💰</div>
                <h1>Financial Planner</h1>
            </div>
            <div class='card'>
                <p style='font-size: 18px; color: #f4f4f5; font-weight: 600; margin-bottom: 8px;'>Verify Your Email</p>
                <p>Hello <strong>{System.Net.WebUtility.HtmlEncode(dto.Name)}</strong>, welcome to Financial Planner! Enter the code below to complete your registration.</p>
                <div class='otp-container'>
                    <div class='otp-box'>{otp}</div>
                </div>
                <p style='text-align: center; color: #71717a; font-size: 13px;'>This code is valid for <strong style='color: #10b981;'>10 minutes</strong></p>
                <div class='warning'>
                    <p>⚠️ If you did not create this account, please ignore this email.</p>
                </div>
            </div>
            <div class='footer'>
                <p>&copy; {DateTime.UtcNow.Year} Financial Planner</p>
            </div>
        </div>
    </div>
</body>
</html>";

        var mailRequest = new MailRequest
        {
            To = dto.Email,
            Subject = "Verify Your Email — Financial Planner",
            Body = htmlBody
        };

        await _emailService.SendEmailAsync(mailRequest);

        _logger.LogInformation("Registration OTP sent to {Email}", MaskEmail(dto.Email));
        return Result.Success("Verification code sent to your email. Please enter the OTP to complete registration.");
    }

    public async Task<Result<string>> CompleteRegistrationAsync(VerifyRegistrationDto dto)
    {
        var db = _redis.Value.GetDatabase();

        // Verify OTP — with the same 5-attempt cap the password-reset flow already has.
        // Without it a 6-digit code could be brute-forced within its 10-minute lifetime.
        var regOtpKey = $"reg-otp:{dto.Email}";
        var regAttemptsKey = $"reg-otp-attempts:{dto.Email}";

        // Reserve the attempt BEFORE checking the code (atomic INCR) so parallel guesses can't exceed the cap.
        var regAttempts = (int)await db.StringIncrementAsync(regAttemptsKey);
        if (regAttempts == 1) await db.KeyExpireAsync(regAttemptsKey, TimeSpan.FromMinutes(10));
        if (regAttempts > 5)
        {
            await db.KeyDeleteAsync(regOtpKey); // force a fresh code
            return Result.Failure<string>(new Error("Auth.TooManyAttempts", "Too many incorrect attempts. Please register again to get a new code."));
        }

        var storedOtp = await db.StringGetAsync(regOtpKey);
        if (storedOtp.IsNullOrEmpty || !HashesEqual(storedOtp.ToString(), HashOtp("reg", dto.Email, dto.Otp ?? string.Empty)))
        {
            return Result.Failure<string>(new Error("Auth.InvalidOtp", "Invalid or expired verification code."));
        }
        await db.KeyDeleteAsync(regAttemptsKey);

        // Retrieve cached registration data
        var registrationJson = await db.StringGetAsync($"reg:{dto.Email}");
        if (registrationJson.IsNullOrEmpty)
            return Result.Failure<string>(new Error("Auth.RegistrationExpired", "Registration session expired. Please register again."));

        var registrationDto = System.Text.Json.JsonSerializer.Deserialize<RegisterUserDto>(registrationJson.ToString());
        if (registrationDto == null)
            return Result.Failure<string>(new Error("Auth.RegistrationError", "Failed to process registration data."));

        // Create user
        var user = new ApplicationUser
        {
            Name = registrationDto.Name,
            DateOfBirth = DateTime.SpecifyKind(registrationDto.DateOfBirth, DateTimeKind.Utc),
            Email = registrationDto.Email,
            UserName = registrationDto.UserName,
            EmailConfirmed = true // Email is now verified via OTP
        };

        // New registrations carry a password hash; "hash:"-less entries are ones queued before this change.
        var result = registrationDto.Password.StartsWith("hash:", StringComparison.Ordinal)
            ? await CreateWithHashAsync(user, registrationDto.Password["hash:".Length..])
            : await _userManager.CreateAsync(user, registrationDto.Password);

        if (!result.Succeeded)
        {
            var errors = result.Errors.Select(e => e.Description).ToList();
            _logger.LogWarning("User registration failed for {Email}. Errors: {Errors}", MaskEmail(dto.Email), string.Join(", ", errors));
            return Result.Failure<string>(new Error("Auth.RegistrationFailed", $"Registration failed: {string.Join(", ", errors)}"));
        }

        // Clean up Redis keys
        await db.KeyDeleteAsync($"reg:{dto.Email}");
        await db.KeyDeleteAsync($"reg-otp:{dto.Email}");

        _logger.LogInformation("User registered successfully via OTP: {Email}", MaskEmail(dto.Email));
        return Result.Success("Account created successfully! You can now log in.");
    }

    private Task<IdentityResult> CreateWithHashAsync(ApplicationUser user, string passwordHash)
    {
        user.PasswordHash = passwordHash;
        return _userManager.CreateAsync(user);
    }

    public async Task<Result<bool>> CheckEmailAsync(string email)
    {
        var user = await _userManager.FindByEmailAsync(email);
        return Result.Success(user == null); // true if available (null user), false if taken
    }

    public async Task<Result<bool>> CheckUserNameAsync(string username)
    {
        var user = await _userManager.FindByNameAsync(username);
        return Result.Success(user == null); // true if available (null user), false if taken
    }

    // ── Sessions & devices ───────────────────────────────────────────────────────────
    // A session = one sign-in on one device. All refresh tokens rotated from the same login share a
    // SessionId (also the "SessionId" claim in the access token). Several sessions can be live at
    // once; the user sees them in Settings and can sign any of them out.
    //
    // Revoked tokens are kept for a day so that a token replayed after it was rotated is recognised
    // as possible theft (and its whole session is signed out), instead of just looking unknown.
    private static readonly TimeSpan RevokedTokenRetention = TimeSpan.FromDays(1);
    private const int MaxDevicesPerUser = 20;
    private const int MaxUserAgentLength = 512;

    private static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "***";
        var at = email.IndexOf('@');
        if (at <= 1) return "***" + (at >= 0 ? email[at..] : "");
        return $"{email[0]}***{email[at..]}";
    }

    private static string MaskName(string? name)
        => string.IsNullOrWhiteSpace(name) ? "***" : name.Length <= 2 ? "***" : $"{name[..2]}***";

    private static string MaskIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return "***";
        var dot = ip.LastIndexOf('.');
        return dot > 0 ? $"{ip[..dot]}.*" : "***";
    }

    private static string? Truncate(string? value, int max)
        => value is { Length: > 0 } && value.Length > max ? value[..max] : value;

    private static void PruneTokens(ApplicationUser user)
        => user.RefreshTokens.RemoveAll(rt =>
            rt.ExpiresUtc <= DateTime.UtcNow ||
            (rt.RevokedUtc != null && rt.RevokedUtc < DateTime.UtcNow - RevokedTokenRetention));

    private void RevokeSessionTokens(ApplicationUser user, string sessionId, string ipAddress)
    {
        foreach (var t in user.RefreshTokens.Where(t => t.SessionId == sessionId && t.RevokedUtc == null))
        {
            t.RevokedUtc = DateTime.UtcNow;
            t.RevokedByIp = ipAddress;
        }
        if (user.CurrentSessionId == sessionId)
            user.CurrentSessionId = null;
        EvictSessionCache(user.Id, sessionId);
    }

    public async Task<Result<LoginResponseDto>> LoginAsync(LoginUserDto dto, string ipAddress, string userAgent, string deviceId)
    {
        var user = await _userManager.Users
            .Include(u => u.RefreshTokens) // Important: Load existing tokens
            .Include(u => u.Devices)
            .FirstOrDefaultAsync(u => u.UserName == dto.UserName);

        // Lockout was configured (5 attempts / 15 min) but never enforced, because plain
        // CheckPasswordAsync does not count failures. Count them explicitly.
        if (user != null && await _userManager.IsLockedOutAsync(user))
        {
            _logger.LogWarning("Login attempt on locked-out account {UserName} from IP {IpAddress}", MaskName(dto.UserName), MaskIp(ipAddress));
            return Result.Failure<LoginResponseDto>(new Error("Auth.LockedOut", "Too many failed attempts. Please try again in a few minutes."));
        }

        if (user == null || !await _userManager.CheckPasswordAsync(user, dto.Password))
        {
            if (user != null)
                await _userManager.AccessFailedAsync(user);

            _logger.LogWarning("Failed login attempt for {UserName} from IP {IpAddress}", MaskName(dto.UserName), MaskIp(ipAddress));
            return Result.Failure<LoginResponseDto>(new Error("Auth.InvalidCredentials", "Invalid username or password."));
        }

        if (user.AccessFailedCount > 0)
            await _userManager.ResetAccessFailedCountAsync(user);

        // A user's very first device is the baseline, not "new". After that, a device id we have not
        // seen for this user is a new device.
        var isNewDevice = user.Devices.Count > 0 && user.Devices.All(d => d.DeviceId != deviceId);

        if (isNewDevice)
        {
            if (!string.IsNullOrEmpty(user.SecurityPasscodeHash) || user.TwoFactorEnabled)
            {
                var supplied = (dto.DeviceVerificationCode ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(supplied))
                {
                    return Result.Failure<LoginResponseDto>(new Error(
                        "Auth.DevicePasscodeRequired",
                        "New device detected. Enter your Security Passcode or Authenticator (TOTP) code to continue."));
                }

                bool ok = false;
                if (!string.IsNullOrEmpty(user.SecurityPasscodeHash))
                {
                    ok = _userManager.PasswordHasher.VerifyHashedPassword(user, user.SecurityPasscodeHash, supplied) != PasswordVerificationResult.Failed;
                }
                if (!ok && user.TwoFactorEnabled)
                {
                    var cleaned = new string(supplied.Where(char.IsDigit).ToArray());
                    ok = await _userManager.VerifyTwoFactorTokenAsync(
                        user, _userManager.Options.Tokens.AuthenticatorTokenProvider, cleaned);
                }

                if (!ok)
                {
                    await _userManager.AccessFailedAsync(user);
                    return Result.Failure<LoginResponseDto>(new Error(
                        "Auth.InvalidOtp",
                        "Invalid Security Passcode or Authenticator code."));
                }
            }
            else if (_sessionSettings.RequireCodeOnNewDevice)
            {
                var verification = await VerifyNewDeviceCodeAsync(user, deviceId, dto.DeviceVerificationCode, userAgent, ipAddress);
                if (verification.IsFailure)
                    return Result.Failure<LoginResponseDto>(verification.Error);
            }
        }

        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid().ToString();
        var cappedUserAgent = Truncate(userAgent, MaxUserAgentLength);

        // Signing in again on the same device replaces that device's old session.
        // Match by DeviceId when present; only fall back to UserAgent when DeviceId is absent
        // (e.g. iOS/Safari PWA process kills) so two different desktops using the same browser
        // (e.g. Edge on Windows) never revoke each other's sessions.
        var sameDeviceSessions = user.RefreshTokens
            .Where(t => t.IsActive && t.SessionId != null &&
                        ((!string.IsNullOrEmpty(deviceId) && t.DeviceId == deviceId) ||
                         ((string.IsNullOrEmpty(deviceId) || string.IsNullOrEmpty(t.DeviceId)) &&
                          !string.IsNullOrEmpty(t.UserAgent) && t.UserAgent == cappedUserAgent)))
            .Select(t => t.SessionId!)
            .Distinct()
            .ToList();
        foreach (var oldSession in sameDeviceSessions)
            RevokeSessionTokens(user, oldSession, ipAddress);

        PruneTokens(user);

        // Cap the number of live sessions: sign out the least recently active ones.
        var maxSessions = Math.Max(1, _sessionSettings.MaxSessionsPerUser);
        var liveSessions = user.RefreshTokens
            .Where(t => t.IsActive && t.SessionId != null)
            .GroupBy(t => t.SessionId!)
            .Select(g => new { Id = g.Key, LastActive = g.Max(t => t.CreatedUtc) })
            .OrderBy(s => s.LastActive)
            .ToList();
        for (var i = 0; i < liveSessions.Count - (maxSessions - 1); i++)
            RevokeSessionTokens(user, liveSessions[i].Id, ipAddress);

        // Remember this device.
        var device = user.Devices.FirstOrDefault(d => d.DeviceId == deviceId);
        if (device == null)
        {
            user.Devices.Add(new UserDevice
            {
                DeviceId = deviceId,
                FirstSeenUtc = now,
                LastSeenUtc = now,
                LastIp = ipAddress,
                UserAgent = cappedUserAgent
            });
        }
        else
        {
            device.LastSeenUtc = now;
            device.LastIp = ipAddress;
            device.UserAgent = cappedUserAgent;
        }
        while (user.Devices.Count > MaxDevicesPerUser)
            user.Devices.Remove(user.Devices.OrderBy(d => d.LastSeenUtc).First());

        // Latest-login audit fields (kept for the admin views; not used to decide anything now).
        user.CurrentSessionId = sessionId;
        user.LastLoginTime = now;
        user.LastSeenUtc = now;
        user.LastKnownIp = ipAddress;
        user.LastKnownUserAgent = cappedUserAgent;

        var accessToken = await GenerateJwtToken(user, sessionId);
        var (refreshToken, rawRefreshToken) = GenerateRefreshToken(ipAddress, sessionId, now, deviceId, cappedUserAgent);
        user.RefreshTokens.Add(refreshToken);

        var updateResult = await UpdateUserWithConcurrencyRetryAsync(user);

        if (!updateResult.Succeeded)
        {
            _logger.LogError("Login failed for {UserName} during DB update. Errors: {Errors}", dto.UserName, string.Join(", ", updateResult.Errors.Select(e => e.Description)));
            return Result.Failure<LoginResponseDto>(new Error("Auth.UpdateFailed", $"Login failed: {string.Join(", ", updateResult.Errors.Select(e => e.Description))}"));
        }

        // Tell the user about a new device. When a code was required the code email already did.
        if (isNewDevice && _sessionSettings.NotifyOnNewDevice && !_sessionSettings.RequireCodeOnNewDevice)
            await SendNewDeviceEmailAsync(user, userAgent, ipAddress, now);

        _logger.LogInformation("User {UserName} logged in from IP {IpAddress} (session {SessionId}, new device: {IsNewDevice})",
            dto.UserName, ipAddress, sessionId, isNewDevice);
        return Result.Success(new LoginResponseDto
        {
            AccessToken = accessToken,
            RefreshToken = rawRefreshToken,
            UserName = user.UserName!
        });
    }

    // Called only after the external authentication handler validates its ticket.
    public async Task<string?> CreateExternalSessionAsync(string userId, string ipAddress, string userAgent, DateTimeOffset expires)
    {
        var user = await _userManager.Users.Include(u => u.RefreshTokens).SingleOrDefaultAsync(u => u.Id == userId);
        if (user is null) return null;

        PruneTokens(user);
        var sessionId = Guid.NewGuid().ToString();
        var now = DateTime.UtcNow;
        var (record, _) = GenerateRefreshToken(ipAddress, sessionId, now, sessionId, Truncate(userAgent, MaxUserAgentLength));
        record.ExpiresUtc = expires.UtcDateTime;
        // Reuse session revocation and SignalR tracking. No refresh credential is issued for this cookie session.
        user.RefreshTokens.Add(record);
        var update = await _userManager.UpdateAsync(user);
        return update.Succeeded ? sessionId : null;
    }

    public async Task<Result<LoginResponseDto>> RefreshTokenAsync(string token, string ipAddress, string deviceId)
    {
        var (hashedToken, legacyToken) = TokenLookup(token);
        var user = await _userManager.Users
            .Include(u => u.RefreshTokens)
            .SingleOrDefaultAsync(u => u.RefreshTokens.Any(t => t.Token == hashedToken || t.Token == legacyToken));

        if (user == null)
        {
            _logger.LogWarning("Refresh token attempt failed. Token not found or user does not exist. IP: {IpAddress}", ipAddress);
            return Result.Failure<LoginResponseDto>(new Error("Auth.InvalidToken", "Invalid token."));
        }

        var refreshToken = user.RefreshTokens.Single(x => x.Token == hashedToken || x.Token == legacyToken);

        // Two tabs refreshing at the same moment: the second one arrives holding a token the first one
        // just rotated. Inside the grace window, and only from the same device, treat it as that
        // race and rotate the session's current token instead of failing (a failure here used to
        // sign the user out everywhere).
        // A phone can also be killed (swiped away from recents) after the server rotated the token but
        // before the new cookie was stored. That device comes back with the old token minutes later, so
        // the same device (matching device cookie) gets the longer SameDevice window.
        var sameDevice = string.Equals(refreshToken.DeviceId, deviceId, StringComparison.Ordinal);
        var graceWindow = TimeSpan.FromSeconds(Math.Max(0, sameDevice
            ? Math.Max(_sessionSettings.RefreshReuseGraceSeconds, _sessionSettings.RefreshSameDeviceGraceSeconds)
            : _sessionSettings.RefreshReuseGraceSeconds));
        if (refreshToken.RevokedUtc != null && refreshToken.SessionId != null &&
            DateTime.UtcNow - refreshToken.RevokedUtc.Value <= graceWindow && sameDevice)
        {
            var successor = user.RefreshTokens
                .Where(t => t.SessionId == refreshToken.SessionId && t.IsActive)
                .OrderByDescending(t => t.CreatedUtc)
                .FirstOrDefault();
            if (successor != null)
                refreshToken = successor;
        }

        if (refreshToken.RevokedUtc != null)
        {
            // A revoked token came back. Within a few seconds that is two tabs racing to refresh;
            // later than that it is a replay (for example a stolen cookie), so sign the whole
            // session out: whoever holds the newer token loses it too.
            if (DateTime.UtcNow - refreshToken.RevokedUtc.Value > graceWindow
                && refreshToken.SessionId != null)
            {
                _logger.LogWarning("Refresh token reuse detected for {UserName} (session {SessionId}) from IP {IpAddress}. Signing the session out.",
                    user.UserName, refreshToken.SessionId, ipAddress);
                RevokeSessionTokens(user, refreshToken.SessionId, ipAddress);
                await UpdateUserWithConcurrencyRetryAsync(user);
            }
            else
            {
                _logger.LogWarning("Refresh token attempt failed. Token is revoked. User: {UserName}, IP: {IpAddress}", user.UserName, ipAddress);
            }
            return Result.Failure<LoginResponseDto>(new Error("Auth.InvalidToken", "Invalid token."));
        }

        if (refreshToken.IsExpired)
        {
            _logger.LogWarning("Refresh token attempt failed. Token expired. User: {UserName}, IP: {IpAddress}", user.UserName, ipAddress);
            return Result.Failure<LoginResponseDto>(new Error("Auth.InvalidToken", "Invalid token."));
        }

        // The token only works together with the device cookie it was issued for. Tokens issued
        // before this feature have no device yet and are bound on first use.
        if (!string.IsNullOrEmpty(refreshToken.DeviceId) &&
            !string.Equals(refreshToken.DeviceId, deviceId, StringComparison.Ordinal))
        {
            _logger.LogWarning("Refresh token for {UserName} presented without its device cookie from IP {IpAddress}. Rejected.", user.UserName, ipAddress);
            return Result.Failure<LoginResponseDto>(new Error("Auth.InvalidToken", "Invalid token."));
        }

        var now = DateTime.UtcNow;
        var sessionId = refreshToken.SessionId ?? user.CurrentSessionId ?? Guid.NewGuid().ToString();

        // Proof the session is still in use.
        user.LastSeenUtc = now;

        // Revoke the old token (Rotation)
        refreshToken.RevokedUtc = now;
        refreshToken.RevokedByIp = ipAddress;

        // Generate new tokens, in the same session on the same device
        var newAccessToken = await GenerateJwtToken(user, sessionId);
        var (newRefreshToken, newRawRefreshToken) = GenerateRefreshToken(ipAddress, sessionId,
            refreshToken.SessionStartedUtc ?? refreshToken.CreatedUtc, deviceId, refreshToken.UserAgent);

        PruneTokens(user);

        user.RefreshTokens.Add(newRefreshToken);
        var persistResult = await UpdateUserWithConcurrencyRetryAsync(user);
        if (!persistResult.Succeeded)
        {
            // Never hand out a refresh token that was not stored: it could not be used (or rotated) later.
            _logger.LogError("Refresh failed for {UserName}: could not persist the rotated token. Errors: {Errors}",
                user.UserName, string.Join(", ", persistResult.Errors.Select(e => e.Description)));
            return Result.Failure<LoginResponseDto>(new Error("Auth.RefreshFailed", "Could not refresh your session. Please sign in again."));
        }

        _logger.LogInformation("Token refreshed successfully for user {UserName} from IP {IpAddress}", user.UserName, ipAddress);

        return Result.Success(new LoginResponseDto
        {
            AccessToken = newAccessToken,
            RefreshToken = newRawRefreshToken,
            UserName = user.UserName!
        });
    }

    public async Task<Result<bool>> LogoutAsync(string token, string ipAddress)
    {
        // Find the user who owns this token
        var (hashedToken, legacyToken) = TokenLookup(token);
        var user = await _userManager.Users
            .Include(u => u.RefreshTokens)
            .SingleOrDefaultAsync(u => u.RefreshTokens.Any(t => t.Token == hashedToken || t.Token == legacyToken));

        if (user == null) return Result.Success(true); // Already logged out effectively

        var refreshToken = user.RefreshTokens.SingleOrDefault(x => x.Token == hashedToken || x.Token == legacyToken);
        if (refreshToken != null && refreshToken.IsActive)
        {
            // Sign out this device only (every token of its session); other devices stay signed in.
            if (refreshToken.SessionId != null)
            {
                RevokeSessionTokens(user, refreshToken.SessionId, ipAddress);
            }
            else
            {
                refreshToken.RevokedUtc = DateTime.UtcNow;
                refreshToken.RevokedByIp = ipAddress;
            }

            await UpdateUserWithConcurrencyRetryAsync(user);
            _logger.LogInformation("Session terminated for {UserName} from IP {IpAddress}", user.UserName, ipAddress);
        }

        return Result.Success(true);
    }

    // ── Session list (Settings > Devices) ────────────────────────────────────────────

    public async Task<Result<List<SessionDto>>> GetSessionsAsync(string userId, string? currentSessionId)
    {
        var now = DateTime.UtcNow;
        var tokens = await _userManager.Users
            .Where(u => u.Id == userId)
            .SelectMany(u => u.RefreshTokens)
            .Where(t => t.RevokedUtc == null && t.ExpiresUtc > now && t.SessionId != null)
            .Select(t => new { t.SessionId, t.SessionStartedUtc, t.CreatedUtc, t.CreatedByIp, t.UserAgent })
            .ToListAsync();

        var sessions = tokens
            .GroupBy(t => t.SessionId!)
            .Select(g =>
            {
                var latest = g.OrderByDescending(t => t.CreatedUtc).First();
                return new SessionDto
                {
                    SessionId = g.Key,
                    Device = Application.Common.Helpers.DeviceInfo.Describe(latest.UserAgent),
                    IpAddress = latest.CreatedByIp,
                    SignedInUtc = g.Min(t => t.SessionStartedUtc ?? t.CreatedUtc),
                    LastActiveUtc = latest.CreatedUtc,
                    IsCurrent = g.Key == currentSessionId
                };
            })
            .OrderByDescending(s => s.IsCurrent)
            .ThenByDescending(s => s.LastActiveUtc)
            .ToList();

        return Result.Success(sessions);
    }

    public async Task<Result<bool>> RevokeSessionAsync(string userId, string sessionId, string ipAddress)
    {
        var user = await _userManager.Users
            .Include(u => u.RefreshTokens)
            .FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null)
            return Result.Failure<bool>(new Error("User.NotFound", "User not found."));

        if (!user.RefreshTokens.Any(t => t.SessionId == sessionId && t.IsActive))
            return Result.Failure<bool>(new Error("Session.NotFound", "That device is no longer signed in."));

        RevokeSessionTokens(user, sessionId, ipAddress);
        var update = await UpdateUserWithConcurrencyRetryAsync(user);
        if (!update.Succeeded)
            return Result.Failure<bool>(new Error("Auth.UpdateFailed", "Could not revoke the session. Try again."));
        _logger.LogInformation("Session {SessionId} signed out by user {UserId}", sessionId, userId);
        return Result.Success(true);
    }

    public async Task<Result<bool>> RevokeOtherSessionsAsync(string userId, string? currentSessionId, string ipAddress)
    {
        var user = await _userManager.Users
            .Include(u => u.RefreshTokens)
            .FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null)
            return Result.Failure<bool>(new Error("User.NotFound", "User not found."));

        var others = user.RefreshTokens
            .Where(t => t.IsActive && t.SessionId != null && t.SessionId != currentSessionId)
            .Select(t => t.SessionId!)
            .Distinct()
            .ToList();
        foreach (var sid in others)
            RevokeSessionTokens(user, sid, ipAddress);

        if (others.Count > 0)
            await UpdateUserWithConcurrencyRetryAsync(user);
        _logger.LogInformation("User {UserId} signed out {Count} other session(s)", userId, others.Count);
        return Result.Success(true);
    }

    // ── New-device verification code (only when Security:Sessions:RequireCodeOnNewDevice is on) ──

    private async Task<Result<bool>> VerifyNewDeviceCodeAsync(
        ApplicationUser user, string deviceId, string? code, string userAgent, string ipAddress)
    {
        var db = _redis.Value.GetDatabase();
        var key = $"dev-otp:{user.Id}:{deviceId}";
        var attemptsKey = $"dev-otp-attempts:{user.Id}:{deviceId}";
        var cooldownKey = $"dev-otp-cool:{user.Id}:{deviceId}";
        var purpose = $"device:{deviceId}";

        if (string.IsNullOrWhiteSpace(code))
        {
            // First step: email a code (at most one a minute), then ask the client to collect it.
            if (!await db.KeyExistsAsync(cooldownKey))
            {
                var otp = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
                await db.StringSetAsync(key, HashOtp(purpose, user.Email!, otp), TimeSpan.FromMinutes(10));
                await db.KeyDeleteAsync(attemptsKey);
                await db.StringSetAsync(cooldownKey, "1", TimeSpan.FromSeconds(60));
                await SendNewDeviceCodeEmailAsync(user, otp, userAgent, ipAddress);
            }
            return Result.Failure<bool>(new Error("Auth.DeviceVerificationRequired",
                "We emailed a verification code to confirm this new device. Enter it to continue."));
        }

        var attempts = (int)await db.StringIncrementAsync(attemptsKey);
        if (attempts == 1) await db.KeyExpireAsync(attemptsKey, TimeSpan.FromMinutes(10));
        if (attempts > 5)
        {
            await db.KeyDeleteAsync(key); // force a fresh code
            return Result.Failure<bool>(new Error("Auth.TooManyAttempts", "Too many incorrect attempts. Sign in again to get a new code."));
        }

        var stored = await db.StringGetAsync(key);
        if (stored.IsNullOrEmpty || !HashesEqual(stored.ToString(), HashOtp(purpose, user.Email!, code.Trim())))
        {
            return Result.Failure<bool>(new Error("Auth.InvalidOtp", "Invalid or expired verification code."));
        }

        await db.KeyDeleteAsync(key);
        await db.KeyDeleteAsync(attemptsKey);
        await db.KeyDeleteAsync(cooldownKey);
        return Result.Success(true);
    }

    // ── Security emails ──────────────────────────────────────────────────────────────

    private static string SecurityEmailShell(string heading, string bodyHtml) => $@"
<!DOCTYPE html>
<html>
<head><meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'></head>
<body style=""margin:0;padding:0;background:#0a0a0f;font-family:'Segoe UI',Arial,sans-serif;"">
  <div style='max-width:520px;margin:0 auto;padding:40px 20px;'>
    <div style='background:#111827;border:1px solid #1f2937;border-radius:20px;padding:32px;'>
      <p style='margin:0 0 4px;color:#10b981;font-size:12px;font-weight:700;letter-spacing:2px;text-transform:uppercase;'>Financial Planner</p>
      <p style='margin:0 0 16px;color:#f4f4f5;font-size:20px;font-weight:700;'>{heading}</p>
      {bodyHtml}
    </div>
    <p style='text-align:center;color:#52525b;font-size:12px;margin:20px 0 0;'>&copy; {DateTime.UtcNow.Year} Financial Planner</p>
  </div>
</body>
</html>";

    private static string DeviceDetailsHtml(string userAgent, string ipAddress, DateTime whenUtc)
    {
        var device = System.Net.WebUtility.HtmlEncode(Application.Common.Helpers.DeviceInfo.Describe(userAgent));
        var ip = System.Net.WebUtility.HtmlEncode(ipAddress);
        return $@"<table style='color:#d4d4d8;font-size:14px;line-height:1.8;margin:0 0 16px;'>
        <tr><td style='color:#71717a;padding-right:16px;'>Device</td><td>{device}</td></tr>
        <tr><td style='color:#71717a;padding-right:16px;'>IP address</td><td>{ip}</td></tr>
        <tr><td style='color:#71717a;padding-right:16px;'>Time</td><td>{whenUtc:yyyy-MM-dd HH:mm} UTC</td></tr>
      </table>";
    }

    private async Task SendNewDeviceEmailAsync(ApplicationUser user, string userAgent, string ipAddress, DateTime whenUtc)
    {
        try
        {
            var body = $@"<p style='color:#a1a1aa;font-size:15px;line-height:1.7;margin:0 0 16px;'>Hello {System.Net.WebUtility.HtmlEncode(user.Name)}, someone signed in to your account from a device we have not seen before.</p>
      {DeviceDetailsHtml(userAgent, ipAddress, whenUtc)}
      <p style='color:#a1a1aa;font-size:14px;line-height:1.7;margin:0 0 12px;'>If this was you, you do not need to do anything.</p>
      <p style='color:#fbbf24;font-size:14px;line-height:1.7;margin:0;'>If it was not you, use <strong>Forgot password</strong> on the sign-in page right away. Resetting your password signs out every device.</p>";

            await _emailService.SendEmailAsync(new MailRequest
            {
                To = user.Email!,
                Subject = "New sign-in to your Financial Planner account",
                Body = SecurityEmailShell("New device sign-in", body)
            });
        }
        catch (Exception ex)
        {
            // A mail problem must never stop a valid login.
            _logger.LogWarning(ex, "Could not send the new-device email to user {UserId}", user.Id);
        }
    }

    private async Task SendNewDeviceCodeEmailAsync(ApplicationUser user, string otp, string userAgent, string ipAddress)
    {
        var body = $@"<p style='color:#a1a1aa;font-size:15px;line-height:1.7;margin:0 0 16px;'>Hello {System.Net.WebUtility.HtmlEncode(user.Name)}, a sign-in from a new device needs your confirmation. Enter this code to continue:</p>
      <p style='text-align:center;margin:24px 0;'><span style='display:inline-block;background:#052e2b;border:2px solid #10b981;border-radius:14px;padding:16px 32px;font-size:34px;font-weight:700;color:#10b981;letter-spacing:8px;'>{otp}</span></p>
      {DeviceDetailsHtml(userAgent, ipAddress, DateTime.UtcNow)}
      <p style='color:#a1a1aa;font-size:13px;line-height:1.7;margin:0 0 8px;'>The code is valid for 10 minutes.</p>
      <p style='color:#fbbf24;font-size:14px;line-height:1.7;margin:0;'>If this was not you, do not share the code, and reset your password.</p>";

        await _emailService.SendEmailAsync(new MailRequest
        {
            To = user.Email!,
            Subject = "Confirm your new device — Financial Planner",
            Body = SecurityEmailShell("Confirm a new device", body)
        });
    }

    public async Task<Result<string>> ForgotPasswordAsync(string email)
    {
        var user = await _userManager.FindByEmailAsync(email);
        if (user == null)
        {
            _logger.LogInformation("Forgot password requested for non-existent email: {Email}", MaskEmail(email));
            // Don't reveal that the user does not exist
            return Result.Success("If an account exists, a password reset email has been sent.");
        }

        var db = _redis.Value.GetDatabase();

        // One reset email per address per 45 s (same reply as always, so nothing is revealed).
        if (!await db.StringSetAsync($"reset-cool:{user.Email!.ToLowerInvariant()}", "1", TimeSpan.FromSeconds(45), When.NotExists))
            return Result.Success("If an account exists, a password reset email has been sent.");

        var redisKey = $"otp-set:{user.Email!.ToLowerInvariant()}";

        // Every resend creates a NEW code and the earlier ones stay valid until the window ends
        // (a slow first email must still work). Only hashes are stored, so a code can't be
        // "reused" any more — each email simply carries its own working code. Capped at 5 live
        // codes so repeated resends can't widen the guessing surface.
        var otp = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
        var otpHash = HashOtp("reset", user.Email!, otp);
        if (await db.SetLengthAsync(redisKey) >= 5)
            await db.KeyDeleteAsync(redisKey);
        await db.SetAddAsync(redisKey, otpHash);
        await db.KeyExpireAsync(redisKey, TimeSpan.FromMinutes(10));

        // Generate a beautiful HTML email template
        var htmlBody = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
    <style>
        @import url('https://fonts.googleapis.com/css2?family=Outfit:wght@300;400;500;600;700&display=swap');
        body {{ margin: 0; padding: 0; font-family: 'Outfit', 'Segoe UI', Arial, sans-serif; background: linear-gradient(135deg, #0a0a0f, #111827, #0a0a0f); }}
        .wrapper {{ min-height: 100vh; padding: 40px 20px; background: linear-gradient(135deg, #0a0a0f 0%, #111827 50%, #0a0a0f 100%); }}
        .container {{ max-width: 520px; margin: 0 auto; }}
        .header {{ text-align: center; padding: 30px 0 20px; }}
        .header-icon {{ display: inline-block; width: 48px; height: 48px; background: linear-gradient(135deg, #059669, #0284c7); border-radius: 14px; line-height: 48px; font-size: 24px; margin-bottom: 12px; }}
        .header h1 {{ margin: 0; font-size: 22px; font-weight: 700; background: linear-gradient(135deg, #10b981, #38bdf8); -webkit-background-clip: text; -webkit-text-fill-color: transparent; background-clip: text; }}
        .card {{ background: rgba(255, 255, 255, 0.05); border: 1px solid rgba(255, 255, 255, 0.08); border-radius: 20px; padding: 36px 32px; backdrop-filter: blur(16px); }}
        .card p {{ color: #a1a1aa; font-size: 15px; line-height: 1.7; margin: 0 0 20px; }}
        .card p strong {{ color: #f4f4f5; }}
        .otp-container {{ text-align: center; margin: 28px 0; }}
        .otp-box {{ display: inline-block; background: linear-gradient(135deg, rgba(5, 150, 105, 0.15), rgba(2, 132, 199, 0.15)); border: 2px solid rgba(16, 185, 129, 0.3); border-radius: 16px; padding: 20px 40px; font-size: 38px; font-weight: 700; color: #10b981; letter-spacing: 8px; font-family: 'Outfit', monospace; }}
        .warning {{ background: rgba(251, 191, 36, 0.08); border: 1px solid rgba(251, 191, 36, 0.15); border-radius: 12px; padding: 14px 18px; margin-top: 24px; }}
        .warning p {{ color: #fbbf24; font-size: 13px; margin: 0; }}
        .footer {{ text-align: center; padding: 24px 0; }}
        .footer p {{ color: #52525b; font-size: 12px; margin: 0; }}
        .footer a {{ color: #10b981; text-decoration: none; }}
    </style>
</head>
<body>
    <div class='wrapper'>
        <div class='container'>
            <div class='header'>
                <div class='header-icon'>💰</div>
                <h1>Financial Planner</h1>
            </div>
            <div class='card'>
                <p style='font-size: 18px; color: #f4f4f5; font-weight: 600; margin-bottom: 8px;'>Password Reset Request</p>
                <p>Hello, we received a request to reset your password. Use the secure One-Time Password below to proceed.</p>
                <div class='otp-container'>
                    <div class='otp-box'>{otp}</div>
                </div>
                <p style='text-align: center; color: #71717a; font-size: 13px;'>This code is valid for <strong style='color: #10b981;'>10 minutes</strong></p>
                <div class='warning'>
                    <p>⚠️ If you did not request this, please ignore this email or contact support.</p>
                </div>
            </div>
            <div class='footer'>
                <p>&copy; {DateTime.UtcNow.Year} Financial Planner &bull; <a href='#'>Privacy Policy</a></p>
            </div>
        </div>
    </div>
</body>
</html>";

        // Send Email via Queue
        var mailRequest = new MailRequest
        {
            To = user.Email!,
            Subject = "Your Password Reset OTP",
            Body = htmlBody
        };

        await _emailService.SendEmailAsync(mailRequest);

        return Result.Success("If an account exists, a password reset email has been sent.");
    }

    // Shared by every OTP-checking path so the attempt limit can't
    // drift out of sync between them. Attempts are tracked in Redis
    // alongside the OTP itself, with the same lifetime — no separate
    // cleanup needed, it expires when the OTP would anyway.
    private async Task<Result<bool>> ValidateOtpWithAttemptLimitAsync(
        StackExchange.Redis.IDatabase db, string email, string providedOtp)
    {
        const int maxAttempts = 5;
        var emailKey = email.Trim().ToLowerInvariant();
        var attemptsKey = $"otp-attempts:{emailKey}";
        var otpKey = $"otp-set:{emailKey}";

        var attempts = (int)await db.StringIncrementAsync(attemptsKey);
        if (attempts == 1) await db.KeyExpireAsync(attemptsKey, TimeSpan.FromMinutes(10));

        if (attempts > maxAttempts)
        {
            return Result.Failure<bool>(new Error(
                "Auth.TooManyAttempts", "Too many incorrect attempts. Request a new code."));
        }

        var providedHash = HashOtp("reset", email, providedOtp ?? string.Empty);

        if (!await db.SetContainsAsync(otpKey, providedHash))
        {
            return Result.Failure<bool>(new Error("Auth.InvalidToken", "Invalid or expired OTP."));
        }

        // Correct on this attempt — the attempt counter no longer
        // serves a purpose, and OTP deletion (already handled by each
        // caller after a fully successful flow) makes it moot anyway.
        await db.KeyDeleteAsync(attemptsKey);

        return Result.Success(true);
    }

    public async Task<Result<bool>> VerifyOtpAsync(VerifyOtpDto dto)
    {
        var db = _redis.Value.GetDatabase();
        return await ValidateOtpWithAttemptLimitAsync(db, dto.Email, dto.Otp);
    }

    public async Task<Result<bool>> ResetPasswordAsync(ResetPasswordDto dto)
    {
        var db = _redis.Value.GetDatabase();
        var otpCheck = await ValidateOtpWithAttemptLimitAsync(db, dto.Email, dto.Otp);
        if (otpCheck.IsFailure)
            return otpCheck;

        var normalizedEmail = _userManager.NormalizeEmail(dto.Email);
        var user = await _userManager.Users
            .Include(u => u.RefreshTokens)
            .FirstOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail);
        if (user == null)
        {
             return Result.Failure<bool>(new Error("Auth.InvalidToken", "Invalid user."));
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var result = await _userManager.ResetPasswordAsync(user, token, dto.NewPassword);

        if (!result.Succeeded)
        {
            var errors = string.Join(", ", result.Errors.Select(e => e.Description));
            return Result.Failure<bool>(new Error("Auth.ResetFailed", $"Password reset failed: {errors}"));
        }

        // A successful reset should invalidate every existing session —
        // otherwise a refresh token obtained before the reset (by an
        // attacker, or on a device the real owner no longer trusts)
        // stays valid afterward, defeating the point of resetting the
        // password at all. Matches the same RemoveAll pattern already
        // used for revocation elsewhere in this file.
        user.RefreshTokens.RemoveAll(rt => true);
        user.CurrentSessionId = null;
        await UpdateUserWithConcurrencyRetryAsync(user);

        // Invalidate OTP
        await db.KeyDeleteAsync($"otp-set:{dto.Email.Trim().ToLowerInvariant()}");

        return Result.Success(true);
    }

    public async Task<Result<UserProfileDto>> GetProfileAsync(string userId)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
            return Result.Failure<UserProfileDto>(new Error("User.NotFound", "User not found."));
        return Result.Success(new UserProfileDto { Name = user.Name ?? string.Empty, Email = user.Email ?? string.Empty, OverspendAlertsEnabled = user.OverspendAlertsEnabled });
    }

    public async Task<Result<UserProfileDto>> UpdateProfileAsync(string userId, UpdateProfileDto dto)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
            return Result.Failure<UserProfileDto>(new Error("User.NotFound", "User not found."));

        var cleanName = dto.Name?.Trim() ?? string.Empty;
        if (cleanName.Length is < 1 or > 100 || cleanName.IndexOfAny(new[] { '<', '>' }) >= 0)
            return Result.Failure<UserProfileDto>(new Error("Profile.InvalidName", "Name must be 1-100 characters and cannot contain < or >."));
        user.Name = cleanName;
        if (dto.OverspendAlertsEnabled.HasValue) user.OverspendAlertsEnabled = dto.OverspendAlertsEnabled.Value;

        var emailChanged = false;
        var wantsEmailChange = !string.IsNullOrWhiteSpace(dto.NewEmail) &&
                                !dto.NewEmail.Equals(user.Email, StringComparison.OrdinalIgnoreCase);

        if (wantsEmailChange)
        {
            if (string.IsNullOrWhiteSpace(dto.CurrentPassword) ||
                !await _userManager.CheckPasswordAsync(user, dto.CurrentPassword))
            {
                return Result.Failure<UserProfileDto>(new Error(
                    "Auth.InvalidPassword",
                    "Your current password is required and must be correct to change your email."));
            }

            var existingUserWithEmail = await _userManager.FindByEmailAsync(dto.NewEmail!);
            if (existingUserWithEmail != null && existingUserWithEmail.Id != userId)
                return Result.Failure<UserProfileDto>(new Error("Auth.EmailInUse", "This email is already in use."));

            // The new address must prove it is reachable and owned: a code is emailed to it first.
            var newEmail = dto.NewEmail!.Trim();
            var db = _redis.Value.GetDatabase();
            var codeKey = $"email-change:{userId}:{newEmail.ToLowerInvariant()}";
            var attemptsKey = $"email-change-attempts:{userId}";

            if (string.IsNullOrWhiteSpace(dto.EmailCode))
            {
                var coolKey = $"email-change-cool:{userId}";
                if (!await db.StringSetAsync(coolKey, "1", TimeSpan.FromSeconds(45), StackExchange.Redis.When.NotExists))
                    return Result.Failure<UserProfileDto>(new Error("Auth.Cooldown", "Please wait a moment before requesting another code."));
                var otp = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
                await db.StringSetAsync(codeKey, HashOtp("email-change", newEmail, otp), TimeSpan.FromMinutes(10));
                await db.KeyDeleteAsync(attemptsKey);
                await _emailService.SendEmailAsync(new MailRequest
                {
                    To = newEmail,
                    Subject = "Confirm your new email — Financial Planner",
                    Body = SecurityEmailShell("Confirm your new email",
                        $"<p style='color:#a1a1aa;font-size:15px;line-height:1.7;margin:0 0 16px;'>Enter this code to confirm this address for your account:</p><p style='text-align:center;margin:24px 0;'><span style='font-size:34px;font-weight:700;color:#10b981;letter-spacing:8px;'>{otp}</span></p><p style='color:#a1a1aa;font-size:13px;margin:0;'>Valid for 10 minutes. If you did not request this, ignore this email.</p>")
                });
                return Result.Failure<UserProfileDto>(new Error("Auth.EmailVerificationRequired",
                    "We sent a code to the new email address. Enter it to confirm the change."));
            }

            var tries = (int)await db.StringIncrementAsync(attemptsKey);
            if (tries == 1) await db.KeyExpireAsync(attemptsKey, TimeSpan.FromMinutes(10));
            var storedCode = await db.StringGetAsync(codeKey);
            if (tries > 5 || storedCode.IsNullOrEmpty ||
                !HashesEqual(storedCode.ToString(), HashOtp("email-change", newEmail, dto.EmailCode.Trim())))
            {
                if (tries > 5) await db.KeyDeleteAsync(codeKey);
                return Result.Failure<UserProfileDto>(new Error("Auth.InvalidOtp", "Invalid or expired verification code."));
            }
            await db.KeyDeleteAsync(codeKey);
            await db.KeyDeleteAsync(attemptsKey);

            user.Email = newEmail;
            user.UserName = newEmail;
            user.EmailConfirmed = true; // proven by the code above
            emailChanged = true;
        }

        var updateResult = await UpdateUserWithConcurrencyRetryAsync(user);
        if (!updateResult.Succeeded)
        {
            var errors = string.Join(", ", updateResult.Errors.Select(e => e.Description));
            return Result.Failure<UserProfileDto>(new Error("Profile.UpdateFailed", errors));
        }

        if (emailChanged)
        {
            // An email change signs every device out: whoever held a stolen session loses it.
            var withTokens = await _userManager.Users.Include(u => u.RefreshTokens).FirstAsync(u => u.Id == userId);
            foreach (var t in withTokens.RefreshTokens.Where(t => t.RevokedUtc == null))
            {
                t.RevokedUtc = DateTime.UtcNow;
                EvictSessionCache(userId, t.SessionId);
            }
            withTokens.CurrentSessionId = null;
            await UpdateUserWithConcurrencyRetryAsync(withTokens);
        }

        return Result.Success(new UserProfileDto
        {
            Name = user.Name,
            Email = user.Email!,
            OverspendAlertsEnabled = user.OverspendAlertsEnabled
        });
    }

    private async Task<string> GenerateJwtToken(ApplicationUser user, string sessionId)
    {
        var jwtKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Key));
        var credentials = new SigningCredentials(jwtKey, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(JwtRegisteredClaimNames.Sub, user.UserName!),
            new Claim(JwtRegisteredClaimNames.Email, user.Email!),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("SessionId", sessionId)
        };

        // Add role claims so [Authorize(Roles = "Admin")] works
        var roles = await _userManager.GetRolesAsync(user);
        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var token = new JwtSecurityToken(
            issuer: _jwtSettings.Issuer,
            audience: _jwtSettings.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwtSettings.DurationInMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    // Refresh tokens are stored as "h1:" + SHA-256 of the value in the cookie, so a database leak or
    // backup cannot be replayed as a login. Tokens issued before this change are still plaintext in
    // the table; they are matched as before and replaced by a hashed one the first time they rotate.
    private const string TokenHashPrefix = "h1:";

    private static string HashRefreshToken(string raw)
        => TokenHashPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    /// <summary>The raw value to look a presented token up with: hash, plus the legacy plaintext form
    /// (never accepted when it already looks like a stored hash, so a leaked hash cannot be presented).</summary>
    private static (string Hashed, string Legacy) TokenLookup(string presented)
        => (HashRefreshToken(presented), presented.StartsWith(TokenHashPrefix, StringComparison.Ordinal) ? "-" : presented);

    private (RefreshToken Entity, string Raw) GenerateRefreshToken(string ipAddress, string sessionId, DateTime sessionStartedUtc, string deviceId, string? userAgent)
    {
        var randomNumber = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(randomNumber);
        var raw = Convert.ToBase64String(randomNumber);

        return (new RefreshToken
        {
            Token = HashRefreshToken(raw),
            ExpiresUtc = DateTime.UtcNow.AddDays(_jwtSettings.RefreshTokenTTL), // Long life
            CreatedUtc = DateTime.UtcNow,
            CreatedByIp = ipAddress,
            SessionId = sessionId,
            SessionStartedUtc = sessionStartedUtc,
            DeviceId = deviceId,
            UserAgent = userAgent
        }, raw);
    }

    private async Task<IdentityResult> UpdateUserWithConcurrencyRetryAsync(ApplicationUser user)
    {
        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded && updateResult.Errors.Any(e => e.Code == "ConcurrencyFailure" || e.Description.Contains("Optimistic concurrency")))
        {
            _logger.LogWarning("Concurrency conflict detected for user {UserId}. Fetching latest ConcurrencyStamp and retrying...", user.Id);

            var latestStamp = await _userManager.Users
                .AsNoTracking()
                .Where(u => u.Id == user.Id)
                .Select(u => u.ConcurrencyStamp)
                .FirstOrDefaultAsync();

            if (latestStamp != null)
            {
                user.ConcurrencyStamp = latestStamp;
                updateResult = await _userManager.UpdateAsync(user);
            }
        }
        return updateResult;
    }

    // ── Passcode, TOTP & Step-Up Verification ─────────────────────────────────────────

    public async Task<Result<SecurityStatusDto>> GetSecurityStatusAsync(string userId)
    {
        var cacheKey = $"sec-status:{userId}";
        if (_memoryCache is not null && _memoryCache.TryGetValue(cacheKey, out SecurityStatusDto? cached) && cached is not null)
            return Result.Success(cached);

        var user = await _userManager.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return Result.Failure<SecurityStatusDto>(new Error("Auth.NotFound", "User not found."));
        var dto = new SecurityStatusDto
        {
            HasPasscode = !string.IsNullOrEmpty(user.SecurityPasscodeHash),
            TwoFactorEnabled = user.TwoFactorEnabled,
            LastSeenReleaseId = user.LastSeenReleaseId,
            SecurityPromptDismissed = user.SecurityPromptDismissed
        };
        _memoryCache?.Set(cacheKey, dto, _cacheSettings.CreateReadEntryOptions());
        return Result.Success(dto);
    }

    public async Task<Result<bool>> SetPasscodeAsync(string userId, SetPasscodeDto dto)
    {
        var code = (dto.Passcode ?? string.Empty).Trim();
        if (code.Length is < 4 or > 8 || !code.All(char.IsDigit))
            return Result.Failure<bool>(new Error("Auth.InvalidPasscode", "Passcode must be 4 to 8 digits."));

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<bool>(new Error("Auth.NotFound", "User not found."));
        if (!await _userManager.CheckPasswordAsync(user, dto.CurrentPassword ?? string.Empty))
            return Result.Failure<bool>(new Error("Auth.InvalidPassword", "Current password is incorrect."));

        user.SecurityPasscodeHash = _userManager.PasswordHasher.HashPassword(user, code);
        var res = await UpdateUserWithConcurrencyRetryAsync(user);
        if (res.Succeeded) EvictSecurityStatusCache(userId);
        return res.Succeeded
            ? Result.Success(true)
            : Result.Failure<bool>(new Error("Auth.PasscodeSaveFailed", "Could not save passcode."));
    }

    public async Task<Result<bool>> RemovePasscodeAsync(string userId, string currentPassword)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<bool>(new Error("Auth.NotFound", "User not found."));
        if (!await _userManager.CheckPasswordAsync(user, currentPassword ?? string.Empty))
            return Result.Failure<bool>(new Error("Auth.InvalidPassword", "Current password is incorrect."));

        user.SecurityPasscodeHash = null;
        var res = await UpdateUserWithConcurrencyRetryAsync(user);
        if (res.Succeeded) EvictSecurityStatusCache(userId);
        return res.Succeeded
            ? Result.Success(true)
            : Result.Failure<bool>(new Error("Auth.PasscodeRemoveFailed", "Could not remove passcode."));
    }

    public async Task<Result<TotpSetupDto>> SetupTotpAsync(string userId)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<TotpSetupDto>(new Error("Auth.NotFound", "User not found."));

        var key = await _userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await _userManager.ResetAuthenticatorKeyAsync(user);
            key = await _userManager.GetAuthenticatorKeyAsync(user);
        }

        var label = Uri.EscapeDataString(user.Email ?? user.UserName ?? "user");
        var uri = $"otpauth://totp/FinPlanner:{label}?secret={key}&issuer=FinPlanner&digits=6";
        return Result.Success(new TotpSetupDto { SecretKey = key ?? string.Empty, OtpAuthUri = uri });
    }

    public async Task<Result<bool>> EnableTotpAsync(string userId, string code)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<bool>(new Error("Auth.NotFound", "User not found."));

        var cleaned = new string((code ?? string.Empty).Where(char.IsDigit).ToArray());
        var valid = await _userManager.VerifyTwoFactorTokenAsync(
            user, _userManager.Options.Tokens.AuthenticatorTokenProvider, cleaned);
        if (!valid)
            return Result.Failure<bool>(new Error("Auth.InvalidTotp", "Invalid 6-digit authenticator code."));

        await _userManager.SetTwoFactorEnabledAsync(user, true);
        EvictSecurityStatusCache(userId);
        return Result.Success(true);
    }

    public async Task<Result<bool>> DisableTotpAsync(string userId, string currentPassword)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<bool>(new Error("Auth.NotFound", "User not found."));
        if (!await _userManager.CheckPasswordAsync(user, currentPassword ?? string.Empty))
            return Result.Failure<bool>(new Error("Auth.InvalidPassword", "Current password is incorrect."));

        await _userManager.SetTwoFactorEnabledAsync(user, false);
        await _userManager.ResetAuthenticatorKeyAsync(user);
        EvictSecurityStatusCache(userId);
        return Result.Success(true);
    }

    public async Task<Result<bool>> MarkReleaseSeenAsync(string userId, int releaseId)
    {
        if (releaseId <= 0) return Result.Success(false);
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<bool>(new Error("Auth.NotFound", "User not found."));

        if (user.LastSeenReleaseId.HasValue && user.LastSeenReleaseId.Value >= releaseId)
            return Result.Success(true);

        user.LastSeenReleaseId = releaseId;
        var res = await UpdateUserWithConcurrencyRetryAsync(user);
        if (res.Succeeded) EvictSecurityStatusCache(userId);
        return res.Succeeded
            ? Result.Success(true)
            : Result.Failure<bool>(new Error("Auth.SeenReleaseFailed", "Could not save seen release."));
    }

    public async Task<Result<bool>> DismissSecurityPromptAsync(string userId)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<bool>(new Error("Auth.NotFound", "User not found."));

        if (user.SecurityPromptDismissed) return Result.Success(true);

        user.SecurityPromptDismissed = true;
        var res = await UpdateUserWithConcurrencyRetryAsync(user);
        if (res.Succeeded) EvictSecurityStatusCache(userId);
        return res.Succeeded
            ? Result.Success(true)
            : Result.Failure<bool>(new Error("Auth.DismissFailed", "Could not update preference."));
    }

    private string SignStepUp(string userId, long expUnix)
    {
        var stepUpKey = SHA256.HashData(Encoding.UTF8.GetBytes("finplanner-stepup-v1|" + _jwtSettings.Key));
        using var hmac = new HMACSHA256(stepUpKey);
        var payload = $"{userId}|{expUnix}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes($"{payload}|{sig}"));
    }

    public async Task<Result<StepUpTokenDto>> VerifyStepUpAsync(string userId, StepUpVerifyDto dto)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<StepUpTokenDto>(new Error("Auth.NotFound", "User not found."));

        bool verified = false;
        if (!string.IsNullOrWhiteSpace(dto.Passcode) && !string.IsNullOrEmpty(user.SecurityPasscodeHash))
        {
            var r = _userManager.PasswordHasher.VerifyHashedPassword(user, user.SecurityPasscodeHash, dto.Passcode.Trim());
            verified = r != PasswordVerificationResult.Failed;
        }
        else if (!string.IsNullOrWhiteSpace(dto.TotpCode) && user.TwoFactorEnabled)
        {
            var cleaned = new string(dto.TotpCode.Where(char.IsDigit).ToArray());
            verified = await _userManager.VerifyTwoFactorTokenAsync(
                user, _userManager.Options.Tokens.AuthenticatorTokenProvider, cleaned);
        }
        else if (!string.IsNullOrWhiteSpace(dto.Password))
        {
            verified = await _userManager.CheckPasswordAsync(user, dto.Password);
        }

        if (!verified)
            return Result.Failure<StepUpTokenDto>(new Error("Auth.StepUpFailed", "Invalid passcode, authenticator code, or password."));

        const int ttlSeconds = 300;
        var exp = DateTimeOffset.UtcNow.AddSeconds(ttlSeconds).ToUnixTimeSeconds();
        return Result.Success(new StepUpTokenDto
        {
            StepUpToken = SignStepUp(userId, exp),
            ExpiresInSeconds = ttlSeconds
        });
    }

    public async Task<Result<bool>> ValidateStepUpTokenAsync(string userId, string? stepUpToken)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return Result.Failure<bool>(new Error("Auth.NotFound", "User not found."));

        // If user hasn't enabled Passcode or TOTP yet, don't block reveal with an unexpected prompt.
        if (string.IsNullOrEmpty(user.SecurityPasscodeHash) && !user.TwoFactorEnabled)
            return Result.Success(true);

        if (string.IsNullOrWhiteSpace(stepUpToken))
            return Result.Failure<bool>(new Error("Auth.StepUpRequired", "Enter your Security Passcode or Authenticator code to reveal this number."));

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(stepUpToken));
            var parts = decoded.Split('|');
            if (parts.Length != 3 || parts[0] != userId || !long.TryParse(parts[1], out var expUnix))
                return Result.Failure<bool>(new Error("Auth.StepUpRequired", "Verification expired or invalid. Please unlock again."));

            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expUnix)
                return Result.Failure<bool>(new Error("Auth.StepUpRequired", "Verification expired. Please unlock again."));

            var expected = SignStepUp(userId, expUnix);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(stepUpToken)))
                return Result.Failure<bool>(new Error("Auth.StepUpRequired", "Verification invalid. Please unlock again."));

            return Result.Success(true);
        }
        catch
        {
            return Result.Failure<bool>(new Error("Auth.StepUpRequired", "Verification invalid. Please unlock again."));
        }
    }
}
