using Microsoft.AspNetCore.Identity;

namespace Domain.Entities;

public class ApplicationUser : IdentityUser, IAuditable
{
    public required string Name { get; set; }
    public DateTime DateOfBirth { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime LastSeenUtc { get; set; }
    
    // Session Tracking
    public string? CurrentSessionId { get; set; }
    public DateTime? LastLoginTime { get; set; }
    public string? LastKnownIp { get; set; }
    public string? LastKnownUserAgent { get; set; }

    /// <summary>
    /// The one real notification preference that currently exists —
    /// controls whether overspend alert emails send. Defaults true so
    /// existing users keep getting alerts unless they explicitly opt out.
    /// </summary>
    /// <summary>Legacy. No longer read — budget emails are controlled by Budget settings (opt-in, off by default).</summary>
    public bool OverspendAlertsEnabled { get; set; } = false;

    /// <summary>Optional PBKDF2-hashed 4-8 digit passcode for step-up verification (e.g. revealing masked account numbers).</summary>
    public string? SecurityPasscodeHash { get; set; }

    /// <summary>Highest ReleaseNote.Id the user has already dismissed in "What's new".</summary>
    public int? LastSeenReleaseId { get; set; }

    /// <summary>True when the user chose "Don't ask again" on the TOTP/Passcode setup prompt.</summary>
    public bool SecurityPromptDismissed { get; set; }

    public List<RefreshToken> RefreshTokens { get; set; } = new();
    public List<UserDevice> Devices { get; set; } = new();
}