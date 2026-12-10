using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Merchants;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Application.Services;

public interface IMerchantService
{
    Task<Result<List<MerchantDto>>> GetAllAsync(string userId);
    Task<Result<PaginatedResult<MerchantDto>>> GetPagedAsync(string userId, int pageNumber, int pageSize, string? search, string? cursor = null);
    Task<Result<MerchantDto>> UpsertAsync(string userId, UpsertMerchantDto dto);
    Task<Result<bool>> DeleteAsync(string userId, int id);
    Task<Result<int?>> SuggestMerchantForDescriptionAsync(string userId, string description);
    Task<Result<List<MerchantSpendingDto>>> GetSpendingByMerchantAsync(string userId, DateTime startDate, DateTime endDate);
}

public class MerchantService : IMerchantService
{
    private readonly IApplicationDbContext _context;
    private readonly IMemoryCache? _memoryCache;
    private readonly CacheSettings _cacheSettings;

    public MerchantService(IApplicationDbContext context, IMemoryCache? memoryCache = null, IOptions<CacheSettings>? cacheOptions = null)
    {
        _context = context;
        _memoryCache = memoryCache;
        _cacheSettings = cacheOptions?.Value ?? new CacheSettings();
    }

    public async Task<Result<List<MerchantDto>>> GetAllAsync(string userId)
    {
        var cacheKey = $"merchants:all:{userId}";
        if (_memoryCache is not null && _memoryCache.TryGetValue(cacheKey, out List<MerchantDto>? cached) && cached is not null)
            return Result.Success(cached);

        var merchants = await _context.Merchants
            .AsNoTracking()
            .Include(m => m.Aliases)
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.Name)
            .Select(m => new MerchantDto
            {
                Id = m.Id,
                Name = m.Name,
                Aliases = m.Aliases.Select(a => a.Alias).ToList()
            })
            .ToListAsync();

        _memoryCache?.Set(cacheKey, merchants, _cacheSettings.CreateReadEntryOptions());
        return Result.Success(merchants);
    }

    /// <summary>One page of merchants, paged in the database, optionally filtered by name or alias.</summary>
    public async Task<Result<PaginatedResult<MerchantDto>>> GetPagedAsync(string userId, int pageNumber, int pageSize, string? search, string? cursor = null)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _context.Merchants.AsNoTracking().Where(m => m.UserId == userId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(m => m.Name.ToLower().Contains(term) || m.Aliases.Any(a => a.Alias.ToLower().Contains(term)));
        }

        // A-Z by name, continued by cursor (no OFFSET, no COUNT after the first page).
        var seeking = KeysetPager.TryDecodeCursor<string>(cursor, out _, out _);
        var total = seeking ? -1 : await query.CountAsync();
        var page = await query.Include(m => m.Aliases).ToKeysetPageAsync(m => m.Name, m => m.Id, false, false, cursor, pageSize,
            skip: (pageNumber - 1) * pageSize);
        var items = page.Items.Select(m => new MerchantDto { Id = m.Id, Name = m.Name, Aliases = m.Aliases.Select(a => a.Alias).ToList() }).ToList();

        return Result.Success(new PaginatedResult<MerchantDto>(items, total, pageNumber, pageSize) { HasMore = page.HasMore, NextCursor = page.NextCursor });
    }

    public async Task<Result<MerchantDto>> UpsertAsync(string userId, UpsertMerchantDto dto)
    {
        var exists = await _context.Merchants.AnyAsync(m =>
            m.UserId == userId && m.Name.ToLower() == dto.Name.Trim().ToLower() &&
            (!dto.Id.HasValue || m.Id != dto.Id.Value));

        if (exists)
            return Result.Failure<MerchantDto>(new Error("Merchant.Duplicate", $"A merchant named '{dto.Name}' already exists."));

        Merchant merchant;
        if (dto.Id.HasValue && dto.Id.Value > 0)
        {
            var existing = await _context.Merchants
                .Include(m => m.Aliases)
                .FirstOrDefaultAsync(m => m.Id == dto.Id.Value);

            if (existing == null || existing.UserId != userId)
                return Result.Failure<MerchantDto>(new Error("Merchant.NotFound", "Merchant not found."));

            existing.Name = dto.Name;
            // Replace the alias set wholesale on edit — simpler and safer
            // than trying to diff old vs. new, and aliases have no
            // identity of their own worth preserving across an edit.
            _context.MerchantAliases.RemoveRange(existing.Aliases);
            existing.Aliases = dto.Aliases
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => new MerchantAlias { Alias = a.Trim(), MerchantId = existing.Id })
                .ToList();

            _context.Merchants.Update(existing);
            merchant = existing;
        }
        else
        {
            merchant = new Merchant
            {
                UserId = userId,
                Name = dto.Name,
                Aliases = dto.Aliases
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .Select(a => new MerchantAlias { Alias = a.Trim() })
                    .ToList()
            };
            _context.Merchants.Add(merchant);
        }

        await _context.SaveChangesAsync();

        return Result.Success(new MerchantDto
        {
            Id = merchant.Id,
            Name = merchant.Name,
            Aliases = merchant.Aliases.Select(a => a.Alias).ToList()
        });
    }

    public async Task<Result<bool>> DeleteAsync(string userId, int id)
    {
        var merchant = await _context.Merchants.FindAsync(id);
        if (merchant == null || merchant.UserId != userId)
            return Result.Failure<bool>(new Error("Merchant.NotFound", "Merchant not found."));

        merchant.IsDeleted = true;
        merchant.DeletedAt = DateTime.UtcNow;
        _context.Merchants.Update(merchant);
        await _context.SaveChangesAsync();

        return Result.Success(true);
    }

    /// <summary>
    /// Given a transaction description, suggests a matching merchant by
    /// checking whether the description CONTAINS any of the user's
    /// merchant names or aliases, after stripping everything but letters
    /// and digits from both sides. "ZEPTO*ORDER#12345" correctly matches
    /// an alias of "zepto" this way. Returns null if nothing matches —
    /// the caller (transaction form) treats this purely as a suggestion,
    /// never auto-applies it.
    /// </summary>
    public async Task<Result<int?>> SuggestMerchantForDescriptionAsync(string userId, string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return Result.Success<int?>(null);

        var normalizedDescription = NormalizeForMatching(description);

        var merchants = await _context.Merchants.AsNoTracking()
            .Include(m => m.Aliases)
            .Where(m => m.UserId == userId && !m.IsDeleted)
            .ToListAsync();

        int? bestMerchantId = null;
        int bestScore = 0;

        foreach (var merchant in merchants)
        {
            var candidates = new List<string> { merchant.Name };
            candidates.AddRange(merchant.Aliases.Select(a => a.Alias));

            foreach (var candidate in candidates)
            {
                var norm = NormalizeForMatching(candidate);
                if (norm.Length < 2) continue;

                int score = 0;
                if (normalizedDescription == norm) score = 1000 + norm.Length;
                else if (normalizedDescription.StartsWith(norm, StringComparison.Ordinal)) score = 500 + norm.Length;
                else if (normalizedDescription.Contains(norm, StringComparison.Ordinal)) score = norm.Length;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestMerchantId = merchant.Id;
                }
            }
        }

        if (bestMerchantId.HasValue)
            return Result.Success<int?>(bestMerchantId);

        // Fallback: learn from the user's past transactions with the same description.
        var trimmedLower = description.Trim().ToLower();
        var learnedMerchantId = await _context.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId && !t.IsDeleted && t.MerchantId != null && t.Description.ToLower() == trimmedLower)
            .GroupBy(t => t.MerchantId!.Value)
            .OrderByDescending(g => g.Count())
            .Select(g => (int?)g.Key)
            .FirstOrDefaultAsync();

        return Result.Success(learnedMerchantId);
    }

    public async Task<Result<List<MerchantSpendingDto>>> GetSpendingByMerchantAsync(string userId, DateTime startDate, DateTime endDate)
    {
        var accountIds = await _context.Accounts
            .Where(a => a.UserId == userId)
            .Select(a => a.Id)
            .ToListAsync();

        var spending = await _context.Transactions
            .Where(t => accountIds.Contains(t.AccountId) && t.MerchantId != null &&
                        t.Type == Domain.Enums.TransactionType.Expense &&
                        t.TransferGroupId == null &&
                        t.Date >= startDate && t.Date <= endDate)
            .GroupBy(t => new { t.MerchantId, t.Merchant!.Name })
            .Select(g => new MerchantSpendingDto
            {
                MerchantId = g.Key.MerchantId!.Value,
                MerchantName = g.Key.Name,
                TotalSpent = g.Sum(t => t.Amount),
                TransactionCount = g.Count()
            })
            .OrderByDescending(m => m.TotalSpent)
            .ToListAsync();

        return Result.Success(spending);
    }

    private static string NormalizeForMatching(string input)
    {
        return new string(input.ToLower().Where(char.IsLetterOrDigit).ToArray());
    }
}
