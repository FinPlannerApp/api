using System;
using System.Linq;
using System.Threading.Tasks;
using Application.Tests.Fixtures;
using Application.DTOs.Accounts;
using Application.Services;
using Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Application.Tests.Unit;

public class AccountServiceTests
{
    [Fact]
    public async Task WalletCorrection_AppendsHistoryAndRejectsAnOutdatedBalance()
    {
        using var context = TestDbContextFactory.Create();
        for (var i = 0; i < 21; i++)
        {
            context.PaymentAppWalletLedgerEntries.Add(new PaymentAppWalletLedgerEntry
            {
                UserId = "user-1", PaymentAppName = "Test app", Date = DateTime.UtcNow.AddDays(-i - 1),
                Amount = 10m, Type = PaymentAppWalletEntryType.Earned
            });
        }
        await context.SaveChangesAsync();
        var service = new AccountService(context, null!, null!);

        var saved = await service.AdjustPaymentAppWalletAsync("user-1", new("Test app", 125m, 210m));
        saved.Value.Should().Be(125m);
        (await service.AdjustPaymentAppWalletAsync("user-1", new("Test app", 100m, 210m))).IsFailure.Should().BeTrue();
        (await service.AdjustPaymentAppWalletAsync("other-user", new("Test app", 100m, 125m))).IsFailure.Should().BeTrue();

        var history = (await service.GetPaymentAppWalletHistoryAsync("user-1", "Test app", 1)).Value;
        history.TotalRecords.Should().Be(22);
        history.Data.Should().HaveCount(20);
        history.Data[0].Amount.Should().Be(85m);
        history.Data[0].Type.Should().Be("Applied");
        (await service.GetPaymentAppWalletHistoryAsync("user-1", "Test app", 2)).Value.Data.Should().HaveCount(2);
        (await service.GetPaymentAppWalletsAsync("user-1", includeRecent: false)).Value.Single().CurrentBalance.Should().Be(125m);
    }

    [Fact]
    public async Task AddAccount_PersistsAccountToDatabase()
    {
        using var context = TestDbContextFactory.Create();

        var account = new Account
        {
            Name = "Savings Account",
            Balance = 15000.50m,
            UserId = "user-123",
            AccountCategoryId = 1,
            IsArchived = false
        };

        context.Accounts.Add(account);
        await context.SaveChangesAsync();

        var retrieved = context.Accounts.FirstOrDefault(a => a.UserId == "user-123");
        retrieved.Should().NotBeNull();
        retrieved!.Name.Should().Be("Savings Account");
        retrieved.Balance.Should().Be(15000.50m);
    }

    [Fact]
    public async Task CalculateTotalBalance_SumsActiveAccountsOnly()
    {
        using var context = TestDbContextFactory.Create();

        context.Accounts.AddRange(
            new Account { Name = "Checking", Balance = 5000m, UserId = "user-1", AccountCategoryId = 1, IsArchived = false },
            new Account { Name = "Investment", Balance = 12000m, UserId = "user-1", AccountCategoryId = 1, IsArchived = false },
            new Account { Name = "Closed Old Account", Balance = 500m, UserId = "user-1", AccountCategoryId = 1, IsArchived = true }
        );
        await context.SaveChangesAsync();

        var activeTotal = context.Accounts
            .Where(a => a.UserId == "user-1" && !a.IsArchived && !a.IsDeleted)
            .Sum(a => a.Balance);

        activeTotal.Should().Be(17000m);
    }
}
