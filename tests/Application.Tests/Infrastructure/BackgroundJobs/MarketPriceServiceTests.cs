using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Domain.Entities;
using Domain.Enums;
using Infrastructure.BackgroundJobs;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Application.Tests.Infrastructure.BackgroundJobs;

public class MarketPriceServiceTests
{
    [Theory]
    [InlineData(InvestmentKind.MutualFund, 200, "135762;INF846K01WO1;-;Axis Children's Fund;Direct Plan;Growth Option;31.7339;10-Dec-2026", true)]
    [InlineData(InvestmentKind.MutualFund, 200, "135762;INF846K01WO1;-;Example fund;31.7339;10-Dec-2026", true)]
    [InlineData(InvestmentKind.MutualFund, 200, "135762;-;-;Example fund;Direct;Growth;N/A;10-Dec-2026", false)]
    [InlineData(InvestmentKind.MutualFund, 200, "135762;-;-;Example fund;Direct;Growth;31.7339;invalid-date", false)]
    [InlineData(InvestmentKind.MutualFund, 503, "", false)]
    [InlineData(InvestmentKind.Stock, 200, """{"chart":{"result":[{"meta":{"regularMarketPrice":31.7339,"regularMarketTime":1796904000}}]}}""", true)]
    [InlineData(InvestmentKind.Stock, 200, """{"chart":{"result":null}}""", false)]
    [InlineData(InvestmentKind.Stock, 503, "", false)]
    public async Task RefreshAsync_UpdatesOnlyWhenTheFeedProvidesAValidPrice(
        InvestmentKind kind, int status, string payload, bool valid)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new ApplicationDbContext(options, new HttpContextAccessor());
        var category = new AccountCategory { Name = "Investments", UserId = "test-user", AccountType = AccountType.Investment };
        context.AccountCategories.Add(category);
        var account = new Account { Name = "Test holding", UserId = "test-user", AccountCategoryId = category.Id };
        context.Accounts.Add(account);
        var previousDate = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var holding = new InvestmentDetails
        {
            AccountId = account.Id,
            Kind = kind,
            Symbol = kind == InvestmentKind.MutualFund ? "135762" : "RELIANCE.NS",
            AutoValuation = true,
            Units = 2,
            LastPrice = 20m,
            LastPriceDate = previousDate,
            CurrentValue = 40m,
            ValuedOn = previousDate
        };
        context.InvestmentDetails.Add(holding);
        await context.SaveChangesAsync();

        using var client = new HttpClient(new FeedResponseHandler((HttpStatusCode)status, payload));
        var service = new MarketPriceService(context, new FeedClientFactory(client), NullLogger<MarketPriceService>.Instance);

        var result = await service.RefreshAsync("test-user", account.Id, CancellationToken.None);
        await context.Entry(holding).ReloadAsync();

        Assert.Equal(valid ? 1 : 0, result.Updated);
        Assert.Equal(valid ? 0 : 1, result.Failed);
        Assert.Equal(valid ? 31.7339m : 20m, holding.LastPrice);
        Assert.Equal(valid ? 63.47m : 40m, holding.CurrentValue);
        if (valid)
        {
            Assert.Equal(new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), holding.LastPriceDate);
            Assert.Null(holding.LastPriceError);
        }
        else
        {
            Assert.Equal(previousDate, holding.LastPriceDate);
            Assert.Equal(previousDate, holding.ValuedOn);
            Assert.False(string.IsNullOrWhiteSpace(holding.LastPriceError));
        }
    }

    private sealed class FeedClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class FeedResponseHandler(HttpStatusCode status, string payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(payload) });
    }
}
