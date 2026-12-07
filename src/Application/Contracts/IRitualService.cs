using Application.Common.Models;
using Application.DTOs.Accounts;

namespace Application.Contracts;

public interface IRitualService
{
    Task<Result<List<MoneyRitualDto>>> GetRitualsAsync(string userId, bool includeArchived = false);
    Task<Result<MoneyRitualDto>> UpsertRitualAsync(string userId, UpsertMoneyRitualDto dto);
    Task<Result<bool>> DeleteRitualAsync(string userId, int id);
    Task<Result<List<RitualRecommendationStepDto>>> GetRecommendationsAsync(string userId, int? sourceAccountId = null);
    Task<Result<List<MonthlyAccountFundingDto>>> GetMonthlyFundingGuideAsync(string userId);
    Task<Result<PreviewRitualResultDto>> PreviewRitualAsync(string userId, int ritualId, PreviewRitualRequestDto dto);
    Task<Result<ExecuteMoneyRitualResultDto>> ExecuteRitualAsync(string userId, int ritualId, ExecuteMoneyRitualDto dto);
}
