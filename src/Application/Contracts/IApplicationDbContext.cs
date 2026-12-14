using Domain.Entities;
using Domain.Entities.Split;
using Microsoft.EntityFrameworkCore;

namespace Application.Contracts;

public interface IApplicationDbContext
{
    DbSet<Account> Accounts { get; }
    DbSet<Transaction> Transactions { get; }
    DbSet<AccountCategory> AccountCategories { get; }
    DbSet<CreditCardDetails> CreditCardDetails { get; }
    DbSet<LoanDetails> LoanDetails { get; }
    DbSet<InvestmentDetails> InvestmentDetails { get; }
    DbSet<BankAccountDetails> BankAccountDetails { get; }
    DbSet<DebitCard> DebitCards { get; }
    DbSet<TransactionCategory> TransactionCategories { get; }
    DbSet<Feedback> Feedbacks { get; }
    DbSet<Budget> Budgets { get; }
    DbSet<UserModuleSetting> UserModuleSettings { get; }
    DbSet<TransactionRule> TransactionRules { get; }
    DbSet<ReminderLog> ReminderLogs { get; }
    DbSet<BudgetAlertEvent> BudgetAlertEvents { get; }
    DbSet<RecurringTransaction> RecurringTransactions { get; }
    DbSet<Subscription> Subscriptions { get; }

    DbSet<ApplicationUser> Users { get; }

    DbSet<Issue> Issues { get; }
    DbSet<IssueDiagnostic> IssueDiagnostics { get; }
    DbSet<IssueTaxonomy> IssueTaxonomies { get; }
    DbSet<IssueComment> IssueComments { get; }
    DbSet<IssueVote> IssueVotes { get; }
    DbSet<CommentVote> CommentVotes { get; }
    DbSet<IssueLabel> IssueLabels { get; }
    DbSet<IssueLabelAssignment> IssueLabelAssignments { get; }
    DbSet<IssueMilestone> IssueMilestones { get; }
    DbSet<IssueAssignee> IssueAssignees { get; }
    DbSet<CommentReaction> CommentReactions { get; }
    DbSet<IssueAttachment> IssueAttachments { get; }
    DbSet<UserGamificationProfile> UserGamificationProfiles { get; }
    DbSet<Badge> Badges { get; }
    DbSet<UserBadge> UserBadges { get; }
    DbSet<IssueStatusHistory> IssueStatusHistories { get; }
    DbSet<IssueRelation> IssueRelations { get; }
    DbSet<IssueActivity> IssueActivities { get; }
    
    DbSet<ChallengeDay> ChallengeDays { get; }
    DbSet<UserChallengeEnrollment> UserChallengeEnrollments { get; }
    DbSet<UserChallengeProgress> UserChallengeProgresses { get; }

    DbSet<DecisionJournalEntry> DecisionJournalEntries { get; }
    DbSet<SavingsBucket> SavingsBuckets { get; }
    DbSet<Merchant> Merchants { get; }
    DbSet<MerchantAlias> MerchantAliases { get; }
    DbSet<Goal> Goals { get; }
    DbSet<InsurancePolicy> InsurancePolicies { get; }
    DbSet<Attachment> Attachments { get; }
    DbSet<CreditCardBill> CreditCardBills { get; }
    DbSet<CreditCardPayment> CreditCardPayments { get; }
    DbSet<CreditCardRewardPoints> CreditCardRewardPoints { get; }
    DbSet<PaymentAppWalletLedgerEntry> PaymentAppWalletLedgerEntries { get; }
    DbSet<CashbackWalletProfile> CashbackWalletProfiles { get; }
    DbSet<MoneyRitual> MoneyRituals { get; }
    DbSet<MoneyRitualStep> MoneyRitualSteps { get; }
    DbSet<SplitGroup> SplitGroups { get; }
    DbSet<SplitGroupMember> SplitGroupMembers { get; }
    DbSet<SplitExpense> SplitExpenses { get; }
    DbSet<SplitExpensePayer> SplitExpensePayers { get; }
    DbSet<SplitExpenseParticipant> SplitExpenseParticipants { get; }
    DbSet<SplitSettlement> SplitSettlements { get; }
    DbSet<SplitGroupInvite> SplitGroupInvites { get; }
    DbSet<SplitActivity> SplitActivities { get; }
    DbSet<SplitRecurringExpense> SplitRecurringExpenses { get; }
    DbSet<BlogPost> BlogPosts { get; }
    DbSet<BlogImage> BlogImages { get; }
    DbSet<BlogPostComment> BlogPostComments { get; }
    DbSet<ReleaseNote> ReleaseNotes { get; }
    DbSet<ReleaseNoteItem> ReleaseNoteItems { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
