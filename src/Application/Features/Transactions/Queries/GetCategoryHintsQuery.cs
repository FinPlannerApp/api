using Application.Common.Helpers;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Merchants;
using Application.DTOs.Transactions;
using Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Application.Features.Transactions.Queries;

public class DescriptionCategoryHintDto
{
    public string Description { get; set; } = string.Empty;
    public TransactionType Type { get; set; }
    public int? TransactionCategoryId { get; set; }
    public int? MerchantId { get; set; }
    public int Count { get; set; }
}

public class AutoCategorizeHintsDto
{
    public List<DescriptionCategoryHintDto> History { get; set; } = new();
    public List<TransactionRuleDto> Rules { get; set; } = new();
    public List<MerchantDto> Merchants { get; set; } = new();
}

public record GetCategoryHintsQuery(string UserId) : IRequest<Result<AutoCategorizeHintsDto>>;

public class GetCategoryHintsQueryHandler : IRequestHandler<GetCategoryHintsQuery, Result<AutoCategorizeHintsDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IMemoryCache? _memoryCache;
    private readonly CacheSettings _cacheSettings;

    public GetCategoryHintsQueryHandler(IApplicationDbContext context, IMemoryCache? memoryCache = null, IOptions<CacheSettings>? cacheOptions = null)
    {
        _context = context;
        _memoryCache = memoryCache;
        _cacheSettings = cacheOptions?.Value ?? new CacheSettings();
    }

    public async Task<Result<AutoCategorizeHintsDto>> Handle(GetCategoryHintsQuery request, CancellationToken ct)
    {
        var userId = request.UserId;
        var cacheKey = $"hints:{userId}";
        if (_memoryCache is not null && _memoryCache.TryGetValue(cacheKey, out AutoCategorizeHintsDto? cached) && cached is not null)
            return Result.Success(cached);

        var recent = await _context.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId
                        && !t.IsDeleted
                        && t.TransferGroupId == null
                        && !string.IsNullOrWhiteSpace(t.Description)
                        && (t.TransactionCategoryId != null || t.MerchantId != null))
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.Id)
            .Take(1500)
            .Select(t => new { t.Description, t.Type, t.TransactionCategoryId, t.MerchantId })
            .ToListAsync(ct);

        var childrenByParent = (await _context.TransactionCategories.AsNoTracking()
            .Where(c => c.UserId == userId && !c.IsDeleted && !c.IsTransferCategory && c.ParentCategoryId != null)
            .Select(c => new { c.Id, c.Name, ParentId = c.ParentCategoryId!.Value })
            .ToListAsync(ct))
            .GroupBy(c => c.ParentId)
            .ToDictionary(g => g.Key, g => g.Select(x => (x.Id, Name: x.Name.Trim().ToLowerInvariant())).ToList());

        int? ResolveCategory(int? catId, string descLower)
        {
            if (!catId.HasValue || !childrenByParent.TryGetValue(catId.Value, out var kids))
                return catId;

            var words = descLower.Split(new[] { ' ', '-', '_', '/', '.', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.Ordinal);
            int? bestChild = null;
            var bestScore = 0;

            foreach (var (id, name) in kids)
            {
                if (name.Length < 2) continue;
                var score = 0;
                if (descLower == name) score = 1000 + name.Length;
                else if (words.Contains(name)) score = 600 + name.Length;
                else if (name.Length >= 3 && descLower.Contains(name, StringComparison.Ordinal)) score = 300 + name.Length;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestChild = id;
                }
            }

            return bestChild ?? catId;
        }

        var history = recent
            .GroupBy(t => new { Desc = t.Description.Trim().ToLowerInvariant(), t.Type })
            .Select(g =>
            {
                var topCat = g.Where(x => x.TransactionCategoryId.HasValue)
                    .GroupBy(x => x.TransactionCategoryId!.Value)
                    .OrderByDescending(cg => cg.Count())
                    .Select(cg => (int?)cg.Key)
                    .FirstOrDefault();
                var resolvedCat = ResolveCategory(topCat, g.Key.Desc);
                var topMerch = g.Where(x => x.MerchantId.HasValue)
                    .GroupBy(x => x.MerchantId!.Value)
                    .OrderByDescending(mg => mg.Count())
                    .Select(mg => (int?)mg.Key)
                    .FirstOrDefault();
                return new DescriptionCategoryHintDto
                {
                    Description = g.Key.Desc,
                    Type = g.Key.Type,
                    TransactionCategoryId = resolvedCat,
                    MerchantId = topMerch,
                    Count = g.Count()
                };
            })
            .OrderByDescending(h => h.Count)
            .Take(300)
            .ToList();

        var rawRules = await _context.TransactionRules.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsDeleted && r.IsActive)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);

        var rules = rawRules.Select(r => new TransactionRuleDto
        {
            Id = r.Id,
            Name = r.Name,
            MatchText = r.MatchText,
            MatchMode = r.MatchMode,
            TypeFilter = r.TypeFilter,
            MinAmount = r.MinAmount,
            MaxAmount = r.MaxAmount,
            TransactionCategoryId = r.TransactionCategoryId,
            MerchantId = r.MerchantId,
            Tags = TransactionTags.Unpack(r.Tags),
            Priority = r.Priority,
            IsActive = r.IsActive
        }).ToList();

        var merchants = await _context.Merchants.AsNoTracking()
            .Include(m => m.Aliases)
            .Where(m => m.UserId == userId && !m.IsDeleted)
            .OrderBy(m => m.Name)
            .Select(m => new MerchantDto
            {
                Id = m.Id,
                Name = m.Name,
                Aliases = m.Aliases.Select(a => a.Alias).ToList()
            })
            .ToListAsync(ct);

        var result = new AutoCategorizeHintsDto
        {
            History = history,
            Rules = rules,
            Merchants = merchants
        };
        _memoryCache?.Set(cacheKey, result, _cacheSettings.CreateReadEntryOptions());
        return Result.Success(result);
    }
}
