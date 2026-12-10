using Microsoft.Extensions.Caching.Memory;

namespace Application;

/// <summary>
/// Configurable in-memory cache lifetimes (override via environment variables, e.g. Cache__ReadSlidingMinutes).
/// </summary>
public class CacheSettings
{
    public const string SectionName = "Cache";

    /// <summary>How long a validated session stays cached between requests (sliding).</summary>
    public int SessionValidationSlidingMinutes { get; set; } = 5;

    /// <summary>Maximum time a validated session stays cached before re-checking DB.</summary>
    public int SessionValidationAbsoluteMinutes { get; set; } = 15;

    /// <summary>Idle sliding TTL for per-user read caches (hints, categories, merchants, security status).</summary>
    public int ReadSlidingMinutes { get; set; } = 20;

    /// <summary>Maximum absolute TTL (in minutes) before capping at end-of-day UTC.</summary>
    public int ReadMaxAbsoluteMinutes { get; set; } = 240;

    /// <summary>When true, read caches also expire at the next UTC midnight.</summary>
    public bool ExpireReadAtUtcMidnight { get; set; } = true;

    /// <summary>Creates MemoryCacheEntryOptions using the configured sliding idle TTL and optional end-of-day UTC cap.</summary>
    public MemoryCacheEntryOptions CreateReadEntryOptions()
    {
        var now = DateTimeOffset.UtcNow;
        var maxAbsolute = now.AddMinutes(Math.Max(1, ReadMaxAbsoluteMinutes));

        if (ExpireReadAtUtcMidnight)
        {
            var nextMidnight = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
            if (nextMidnight < maxAbsolute)
                maxAbsolute = nextMidnight;
        }

        return new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(Math.Max(1, ReadSlidingMinutes)),
            AbsoluteExpiration = maxAbsolute
        };
    }

    /// <summary>Creates MemoryCacheEntryOptions for cached session validation.</summary>
    public MemoryCacheEntryOptions CreateSessionEntryOptions() => new()
    {
        SlidingExpiration = TimeSpan.FromMinutes(Math.Max(1, SessionValidationSlidingMinutes)),
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(Math.Max(1, SessionValidationAbsoluteMinutes))
    };
}
