namespace Application.DTOs.Auth;

public class SecurityStatusDto
{
    public bool HasPasscode { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public int? LastSeenReleaseId { get; set; }
    public bool SecurityPromptDismissed { get; set; }
}

public class MarkReleaseSeenDto
{
    public int ReleaseId { get; set; }
}

public class SetPasscodeDto
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string Passcode { get; set; } = string.Empty;
}

public class VerifyPasswordDto
{
    public string CurrentPassword { get; set; } = string.Empty;
}

public class TotpSetupDto
{
    public string SecretKey { get; set; } = string.Empty;
    public string OtpAuthUri { get; set; } = string.Empty;
}

public class VerifyCodeDto
{
    public string Code { get; set; } = string.Empty;
}

public class StepUpVerifyDto
{
    public string? Passcode { get; set; }
    public string? TotpCode { get; set; }
    public string? Password { get; set; }
}

public class StepUpTokenDto
{
    public string StepUpToken { get; set; } = string.Empty;
    public int ExpiresInSeconds { get; set; } = 300;
}
