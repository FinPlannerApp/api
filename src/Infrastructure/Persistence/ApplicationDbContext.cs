using Application.Contracts;
using Domain.Entities;
using Domain.Entities.Split;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using System.Security.Claims;
using System.Text.Json;

namespace Infrastructure.Persistence;

public class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter() : base(
        v => v.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(v, DateTimeKind.Utc)
            : (v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc))
    {
    }
}

public class NullableUtcDateTimeConverter : ValueConverter<DateTime?, DateTime?>
{
    public NullableUtcDateTimeConverter() : base(
        v => !v.HasValue
            ? v
            : (v.Value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)
                : (v.Value.Kind == DateTimeKind.Local ? v.Value.ToUniversalTime() : v.Value)),
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v)
    {
    }
}

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>, IApplicationDbContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    // --- DbSets for Main Entities ---
    public DbSet<Account> Accounts { get; set; }
    public DbSet<AccountCategory> AccountCategories { get; set; }
    public DbSet<Transaction> Transactions { get; set; }
    public DbSet<CreditCardDetails> CreditCardDetails { get; set; }
    public DbSet<LoanDetails> LoanDetails { get; set; }
    public DbSet<InvestmentDetails> InvestmentDetails { get; set; }
    public DbSet<BankAccountDetails> BankAccountDetails { get; set; }
    public DbSet<DebitCard> DebitCards { get; set; }
    public DbSet<TransactionCategory> TransactionCategories { get; set; }
    public DbSet<Feedback> Feedbacks { get; set; }
    public DbSet<Budget> Budgets { get; set; }
    public DbSet<UserModuleSetting> UserModuleSettings { get; set; }
    public DbSet<TransactionRule> TransactionRules { get; set; }
    public DbSet<ReminderLog> ReminderLogs { get; set; }
    public DbSet<BudgetAlertEvent> BudgetAlertEvents { get; set; }
    public DbSet<RecurringTransaction> RecurringTransactions { get; set; }
    public DbSet<Subscription> Subscriptions { get; set; }

    // --- DbSets for Log Entities ---
    public DbSet<AccountLog> AccountLogs { get; set; }
    public DbSet<AccountCategoryLog> AccountCategoryLogs { get; set; }
    public DbSet<TransactionLog> TransactionLogs { get; set; }
    public DbSet<TransactionCategoryLog> TransactionCategoryLogs { get; set; }
    public DbSet<FeedbackLog> FeedbackLogs { get; set; }

    // --- DbSets for Issue System ---
    public DbSet<Issue> Issues { get; set; }
    public DbSet<IssueDiagnostic> IssueDiagnostics { get; set; }
    public DbSet<IssueTaxonomy> IssueTaxonomies { get; set; }
    public DbSet<IssueComment> IssueComments { get; set; }
    public DbSet<IssueVote> IssueVotes { get; set; }
    public DbSet<CommentVote> CommentVotes { get; set; }
    public DbSet<IssueLabel> IssueLabels { get; set; }
    public DbSet<IssueLabelAssignment> IssueLabelAssignments { get; set; }
    public DbSet<IssueMilestone> IssueMilestones { get; set; }
    public DbSet<IssueAssignee> IssueAssignees { get; set; }
    public DbSet<CommentReaction> CommentReactions { get; set; }
    public DbSet<IssueAttachment> IssueAttachments { get; set; }
    public DbSet<UserGamificationProfile> UserGamificationProfiles { get; set; }
    public DbSet<Badge> Badges { get; set; }
    public DbSet<UserBadge> UserBadges { get; set; }
    public DbSet<IssueStatusHistory> IssueStatusHistories { get; set; }
    public DbSet<IssueRelation> IssueRelations { get; set; }
    public DbSet<IssueActivity> IssueActivities { get; set; }

    public DbSet<ChallengeDay> ChallengeDays { get; set; }
    public DbSet<UserChallengeEnrollment> UserChallengeEnrollments { get; set; }
    public DbSet<UserChallengeProgress> UserChallengeProgresses { get; set; }

    public DbSet<DecisionJournalEntry> DecisionJournalEntries => Set<DecisionJournalEntry>();
    public DbSet<SavingsBucket> SavingsBuckets => Set<SavingsBucket>();
    public DbSet<Merchant> Merchants => Set<Merchant>();
    public DbSet<MerchantAlias> MerchantAliases => Set<MerchantAlias>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<InsurancePolicy> InsurancePolicies => Set<InsurancePolicy>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<CreditCardBill> CreditCardBills => Set<CreditCardBill>();
    public DbSet<CreditCardPayment> CreditCardPayments => Set<CreditCardPayment>();
    public DbSet<CreditCardRewardPoints> CreditCardRewardPoints => Set<CreditCardRewardPoints>();
    public DbSet<PaymentAppWalletLedgerEntry> PaymentAppWalletLedgerEntries => Set<PaymentAppWalletLedgerEntry>();
    public DbSet<CashbackWalletProfile> CashbackWalletProfiles => Set<CashbackWalletProfile>();
    public DbSet<MoneyRitual> MoneyRituals => Set<MoneyRitual>();
    public DbSet<MoneyRitualStep> MoneyRitualSteps => Set<MoneyRitualStep>();
    public DbSet<SplitGroup> SplitGroups => Set<SplitGroup>();
    public DbSet<SplitGroupMember> SplitGroupMembers => Set<SplitGroupMember>();
    public DbSet<SplitExpense> SplitExpenses => Set<SplitExpense>();
    public DbSet<SplitExpensePayer> SplitExpensePayers => Set<SplitExpensePayer>();
    public DbSet<SplitExpenseParticipant> SplitExpenseParticipants => Set<SplitExpenseParticipant>();
    public DbSet<SplitSettlement> SplitSettlements => Set<SplitSettlement>();
    public DbSet<SplitGroupInvite> SplitGroupInvites => Set<SplitGroupInvite>();
    public DbSet<SplitActivity> SplitActivities => Set<SplitActivity>();
    public DbSet<SplitRecurringExpense> SplitRecurringExpenses => Set<SplitRecurringExpense>();
    public DbSet<BlogPost> BlogPosts => Set<BlogPost>();
    public DbSet<BlogImage> BlogImages => Set<BlogImage>();
    public DbSet<BlogPostComment> BlogPostComments => Set<BlogPostComment>();
    public DbSet<ReleaseNote> ReleaseNotes => Set<ReleaseNote>();
    public DbSet<ReleaseNoteItem> ReleaseNoteItems => Set<ReleaseNoteItem>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, IHttpContextAccessor httpContextAccessor) : base(options)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        configurationBuilder
            .Properties<DateTime>()
            .HaveConversion<UtcDateTimeConverter>();

        configurationBuilder
            .Properties<DateTime?>()
            .HaveConversion<NullableUtcDateTimeConverter>();
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        NormalizeDateTimeKinds();
        var auditEntries = OnBeforeSaveChanges();
        SetAuditProperties();
        // SEC-33: the change and its audit rows are one atomic unit. If the caller already opened a
        // transaction we join it; otherwise we open one just for these two saves, so a crash between them
        // can no longer leave a saved change with no audit trail.
        if (auditEntries.Count == 0 || Database.CurrentTransaction != null || !Database.IsRelational())
        {
            var saved = await base.SaveChangesAsync(cancellationToken);
            await OnAfterSaveChanges(auditEntries, cancellationToken);
            return saved;
        }

        await using var tx = await Database.BeginTransactionAsync(cancellationToken);
        var result = await base.SaveChangesAsync(cancellationToken);
        await OnAfterSaveChanges(auditEntries, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return result;
    }

    public override int SaveChanges()
    {
        NormalizeDateTimeKinds();
        var auditEntries = OnBeforeSaveChanges();
        SetAuditProperties();
        return base.SaveChanges();
    }

    private void NormalizeDateTimeKinds()
    {
        var entries = ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified);

        foreach (var entry in entries)
        {
            foreach (var property in entry.Properties)
            {
                if (property.CurrentValue is DateTime dateTime)
                {
                    if (dateTime.Kind == DateTimeKind.Unspecified)
                    {
                        property.CurrentValue = DateTime.SpecifyKind(dateTime, DateTimeKind.Utc);
                    }
                    else if (dateTime.Kind == DateTimeKind.Local)
                    {
                        property.CurrentValue = dateTime.ToUniversalTime();
                    }
                }
            }
        }
    }

    private void SetAuditProperties()
    {
        // FIX: Track IAuditable instead of BaseEntity to catch ApplicationUser too
        var entries = ChangeTracker.Entries<IAuditable>();
        foreach (var entry in entries)
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = DateTime.UtcNow;
                entry.Entity.UpdatedAt = DateTime.UtcNow;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = DateTime.UtcNow;
            }
        }
    }

    private List<AuditEntry> OnBeforeSaveChanges()
    {
        // FIX: Use IAuditable here as well
        var entries = ChangeTracker.Entries<IAuditable>().ToList();
        var auditEntries = new List<AuditEntry>();
        var userId = _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

        foreach (var entry in entries)
        {
            if (entry.State == EntityState.Detached || entry.State == EntityState.Unchanged)
                continue;

            var auditEntry = new AuditEntry(entry) { TableName = entry.Metadata.GetTableName()!, UserId = userId };

            foreach (var property in entry.Properties)
            {
                if (property.IsTemporary) continue;
                string propertyName = property.Metadata.Name;
                if (property.Metadata.IsPrimaryKey())
                {
                    auditEntry.KeyValues[propertyName] = property.CurrentValue!;
                    continue;
                }
                switch (entry.State)
                {
                    case EntityState.Added:
                        auditEntry.Action = "CREATE";
                        auditEntry.NewValues[propertyName] = property.CurrentValue!;
                        break;
                    case EntityState.Deleted:
                        auditEntry.Action = "DELETE";
                        auditEntry.OldValues[propertyName] = property.OriginalValue!;
                        break;
                    case EntityState.Modified:
                        if (property.IsModified)
                        {
                            auditEntry.Action = "UPDATE";
                            auditEntry.OldValues[propertyName] = property.OriginalValue!;
                            auditEntry.NewValues[propertyName] = property.CurrentValue!;
                        }
                        break;
                }
            }
            if (!string.IsNullOrEmpty(auditEntry.Action))
            {
                auditEntries.Add(auditEntry);
            }
        }
        return auditEntries;
    }

    private async Task OnAfterSaveChanges(List<AuditEntry> auditEntries, CancellationToken cancellationToken = default)
    {
        if (auditEntries == null || auditEntries.Count == 0)
            return;

        foreach (var auditEntry in auditEntries)
        {
            // FIX: Check if entity is supported for logging BEFORE accessing ID
            AuditLog? log = auditEntry.Entry.Entity switch
            {
                Account _ => new AccountLog(),
                AccountCategory _ => new AccountCategoryLog(),
                Transaction _ => new TransactionLog(),
                TransactionCategory _ => new TransactionCategoryLog(),
                Feedback _ => new FeedbackLog(),
                _ => null
            };

            if (log == null) continue;

            // Safe to access ID now
            int entityId = Convert.ToInt32(auditEntry.Entry.Property("Id").CurrentValue);
            var oldData = auditEntry.OldValues.Count == 0 ? null : JsonSerializer.Serialize(auditEntry.OldValues);
            var newData = auditEntry.NewValues.Count == 0 ? null : JsonSerializer.Serialize(auditEntry.NewValues);

            log.EntityId = entityId;
            log.Action = auditEntry.Action;
            log.OldData = oldData;
            log.NewData = newData;
            log.ChangedByUserId = auditEntry.UserId;
            log.ChangedAt = DateTime.UtcNow;

            await this.AddAsync(log, cancellationToken);
        }
        // Written in the same transaction as the change itself (see SaveChangesAsync).
        await base.SaveChangesAsync(cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Optimistic concurrency control on Account balance operations using PostgreSQL xmin column
        builder.Entity<Account>().Property<uint>("xmin").IsRowVersion();

        builder.Entity<OutboxMessage>(e =>
        {
            e.ToTable("OutboxMessages");
            e.HasKey(x => x.Id);
            e.Property(x => x.EventType).HasMaxLength(100).IsRequired();
            e.Property(x => x.PayloadJson).IsRequired();
            e.HasIndex(x => x.NextAttemptAt).HasFilter("\"ProcessedAt\" IS NULL");
        });

        // --- IDENTITY SCHEMA ---
        builder.Entity<ApplicationUser>(e => {
            e.ToTable("Users", "identity");
            e.OwnsMany(p => p.RefreshTokens, a =>
            {
                a.ToTable("RefreshTokens", "identity");
                a.WithOwner().HasForeignKey("UserId");
            });
            e.OwnsMany(p => p.Devices, a =>
            {
                a.ToTable("UserDevices", "identity");
                a.WithOwner().HasForeignKey("UserId");
                a.HasIndex("UserId", nameof(UserDevice.DeviceId)).IsUnique();
            });
        });
        builder.Entity<IdentityRole>(e => e.ToTable("Roles", "identity"));
        builder.Entity<IdentityUserRole<string>>(e => e.ToTable("UserRoles", "identity"));
        builder.Entity<IdentityUserClaim<string>>(e => e.ToTable("UserClaims", "identity"));
        builder.Entity<IdentityUserLogin<string>>(e => e.ToTable("UserLogins", "identity"));
        builder.Entity<IdentityRoleClaim<string>>(e => e.ToTable("RoleClaims", "identity"));
        builder.Entity<IdentityUserToken<string>>(e => e.ToTable("UserTokens", "identity"));

        // --- ACCOUNTS SCHEMA ---
        builder.Entity<Account>(e =>
        {
            e.ToTable("Accounts", "accounts");
            // e.HasQueryFilter(a => !a.IsDeleted); // Moved to global filters
        });
        builder.Entity<AccountCategory>(e =>
        {
            e.ToTable("AccountCategories", "accounts");
            e.HasIndex(ac => new { ac.UserId, ac.Name }).IsUnique();
            // e.HasQueryFilter(ac => !ac.IsDeleted); // Moved to global filters
        });
        builder.Entity<AccountLog>(e => e.ToTable("AccountLogs", "accounts"));
        builder.Entity<AccountCategoryLog>(e => e.ToTable("AccountCategoryLogs", "accounts"));

        builder.Entity<CreditCardDetails>(e =>
        {
            e.ToTable("CreditCardDetails", "accounts");
            e.Property(d => d.CardNetwork).HasMaxLength(32);
            e.Property(d => d.CardTier).HasMaxLength(64);
            e.HasIndex(d => d.AccountId).IsUnique(); // enforces the 1:1 relationship
            e.HasOne(d => d.Account)
                .WithOne(a => a.CreditCardDetails)
                .HasForeignKey<CreditCardDetails>(d => d.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<LoanDetails>(e =>
        {
            e.ToTable("LoanDetails", "accounts");
            e.HasIndex(d => d.AccountId).IsUnique();
            e.HasOne(d => d.Account)
                .WithOne(a => a.LoanDetails)
                .HasForeignKey<LoanDetails>(d => d.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<InvestmentDetails>(e =>
        {
            e.ToTable("InvestmentDetails", "accounts");
            e.HasIndex(d => d.AccountId).IsUnique();
            e.Property(d => d.CurrentValue).HasColumnType("numeric(18,2)");
            e.Property(d => d.Units).HasColumnType("numeric(18,4)");
            e.Property(d => d.LastPrice).HasColumnType("numeric(18,4)");
            e.Property(d => d.EmployeeEpf).HasColumnType("numeric(18,2)");
            e.Property(d => d.EmployerEpf).HasColumnType("numeric(18,2)");
            e.Property(d => d.PensionEps).HasColumnType("numeric(18,2)");
            e.HasOne(d => d.Account)
                .WithOne(a => a.InvestmentDetails)
                .HasForeignKey<InvestmentDetails>(d => d.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<BankAccountDetails>(e =>
        {
            e.ToTable("BankAccountDetails", "accounts");
            e.HasIndex(d => d.AccountId).IsUnique();
            e.HasOne(d => d.Account)
                .WithOne(a => a.BankAccountDetails)
                .HasForeignKey<BankAccountDetails>(d => d.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<DebitCard>(e =>
        {
            e.ToTable("DebitCards", "accounts");
            e.Property(c => c.Label).HasMaxLength(64);
            e.Property(c => c.CardNetwork).HasMaxLength(32);
            e.Property(c => c.CardTier).HasMaxLength(64);
            e.Property(c => c.Last4).HasMaxLength(4);
            e.HasOne(c => c.Account)
                .WithMany(a => a.DebitCards)
                .HasForeignKey(c => c.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CreditCardBill>(e =>
        {
            e.ToTable("CreditCardBills", "accounts");
            e.Property(b => b.PaidAmount).HasColumnType("numeric(18,2)");
            e.Property(b => b.RemainingAmount).HasColumnType("numeric(18,2)");
            e.HasIndex(b => new { b.AccountId, b.StatementDate }).IsUnique();
            e.HasOne(b => b.Account)
                .WithMany()
                .HasForeignKey(b => b.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // --- TRANSACTIONS SCHEMA ---
        builder.Entity<Transaction>(e =>
        {
            e.ToTable("Transactions", "transactions");
            // Soft delete filter — excluded from all queries unless explicitly ignored // Moved to global filters
            // e.HasQueryFilter(t => !t.IsDeleted);
            // Critical performance indexes for dashboard/list queries
            e.HasIndex(t => new { t.AccountId, t.Date });
            e.HasIndex(t => t.TransactionCategoryId);
            // Financial integrity: amounts must always be positive
            e.ToTable(tb => tb.HasCheckConstraint("CK_Transaction_Amount_Positive", "\"Amount\" > 0"));
            
            e.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<TransactionCategory>(e =>
        {
            e.ToTable("TransactionCategories", "transactions");
            e.HasIndex(tc => new { tc.UserId, tc.Name }).IsUnique();
            e.HasOne(tc => tc.ParentCategory)
                .WithMany(tc => tc.SubCategories)
                .HasForeignKey(tc => tc.ParentCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<TransactionLog>(e => e.ToTable("TransactionLogs", "transactions"));
        builder.Entity<TransactionCategoryLog>(e => e.ToTable("TransactionCategoryLogs", "transactions"));

        builder.Entity<DecisionJournalEntry>(e =>
        {
            e.ToTable("DecisionJournalEntries", "transactions");
            e.HasIndex(d => new { d.UserId, d.DecisionDate });
        });

        // --- FEEDBACK SCHEMA ---
        builder.Entity<Feedback>(e => e.ToTable("Feedbacks", "feedback"));
        builder.Entity<FeedbackLog>(e => e.ToTable("FeedbackLogs", "feedback"));

        // --- CHALLENGE SCHEMA ---
        builder.Entity<ChallengeDay>(e =>
        {
            e.ToTable("ChallengeDays", "challenges");
            e.HasIndex(cd => cd.DayNumber).IsUnique();
        });
        builder.Entity<UserChallengeEnrollment>(e =>
        {
            e.ToTable("UserChallengeEnrollments", "challenges");
            e.HasIndex(uce => uce.UserId).IsUnique();
        });
        builder.Entity<UserChallengeProgress>(e =>
        {
            e.ToTable("UserChallengeProgresses", "challenges");
            e.HasIndex(ucp => new { ucp.UserId, ucp.ChallengeDayId }).IsUnique();

            e.HasOne(ucp => ucp.ChallengeDay)
                .WithMany()
                .HasForeignKey(ucp => ucp.ChallengeDayId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // --- Soft Delete Global Filters ---
        builder.Entity<Transaction>().HasQueryFilter(t => !t.IsDeleted);
        builder.Entity<Account>().HasQueryFilter(a => !a.IsDeleted);
        builder.Entity<AccountCategory>().HasQueryFilter(c => !c.IsDeleted);
        builder.Entity<TransactionCategory>().HasQueryFilter(c => !c.IsDeleted);
        builder.Entity<Budget>().HasQueryFilter(b => !b.IsDeleted);
        builder.Entity<UserModuleSetting>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<BudgetAlertEvent>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<RecurringTransaction>().HasQueryFilter(rt => !rt.IsDeleted);
        builder.Entity<Subscription>().HasQueryFilter(s => !s.IsDeleted);
        builder.Entity<Issue>().HasQueryFilter(i => !i.IsDeleted);
        builder.Entity<IssueDiagnostic>().HasQueryFilter(d => !d.IsDeleted);
        builder.Entity<IssueComment>().HasQueryFilter(c => !c.IsDeleted);
        builder.Entity<ChallengeDay>().HasQueryFilter(cd => !cd.IsDeleted);
        builder.Entity<UserChallengeEnrollment>().HasQueryFilter(uce => !uce.IsDeleted);
        builder.Entity<UserChallengeProgress>().HasQueryFilter(ucp => !ucp.IsDeleted);
        builder.Entity<DecisionJournalEntry>().HasQueryFilter(d => !d.IsDeleted);
        builder.Entity<SavingsBucket>().HasQueryFilter(sb => !sb.IsDeleted);
        builder.Entity<Merchant>().HasQueryFilter(m => !m.IsDeleted);
        builder.Entity<TransactionRule>().HasQueryFilter(r => !r.IsDeleted);
        builder.Entity<MerchantAlias>().HasQueryFilter(ma => !ma.IsDeleted);
        builder.Entity<Goal>().HasQueryFilter(g => !g.IsDeleted);
        builder.Entity<InsurancePolicy>().HasQueryFilter(p => !p.IsDeleted);
        builder.Entity<Attachment>().HasQueryFilter(a => !a.IsDeleted);
        builder.Entity<CreditCardBill>().HasQueryFilter(b => !b.IsDeleted);
        builder.Entity<CreditCardPayment>().HasQueryFilter(p => !p.IsDeleted);
        builder.Entity<SplitGroup>().HasQueryFilter(g => !g.IsDeleted);
        builder.Entity<SplitGroupMember>().HasQueryFilter(m => !m.IsDeleted);
        builder.Entity<SplitExpense>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<SplitExpensePayer>().HasQueryFilter(p => !p.IsDeleted);
        builder.Entity<SplitExpenseParticipant>().HasQueryFilter(p => !p.IsDeleted);
        builder.Entity<SplitSettlement>().HasQueryFilter(s => !s.IsDeleted);
        builder.Entity<SplitGroupInvite>().HasQueryFilter(i => !i.IsDeleted);
        builder.Entity<SplitActivity>().HasQueryFilter(a => !a.IsDeleted);
        builder.Entity<SplitRecurringExpense>().HasQueryFilter(r => !r.IsDeleted);

        // --- SPLIT MODULE SCHEMA ---
        builder.Entity<SplitGroup>(e =>
        {
            e.ToTable("SplitGroups", "split");
            e.HasIndex(g => g.ShareToken).IsUnique();
            e.HasIndex(g => g.CreatedByUserId);
        });

        builder.Entity<SplitGroupMember>(e =>
        {
            e.ToTable("SplitGroupMembers", "split");
            e.HasOne(m => m.SplitGroup).WithMany(g => g.Members)
                .HasForeignKey(m => m.SplitGroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => m.LinkedUserId);
        });

        builder.Entity<SplitExpense>(e =>
        {
            e.ToTable("SplitExpenses", "split");
            e.HasOne(x => x.SplitGroup).WithMany(g => g.Expenses)
                .HasForeignKey(x => x.SplitGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SplitExpensePayer>(e =>
        {
            e.ToTable("SplitExpensePayers", "split");
            e.HasOne(p => p.SplitExpense).WithMany(x => x.Payers)
                .HasForeignKey(p => p.SplitExpenseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.SplitGroupMember).WithMany(m => m.PaidExpenses)
                .HasForeignKey(p => p.SplitGroupMemberId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SplitExpenseParticipant>(e =>
        {
            e.ToTable("SplitExpenseParticipants", "split");
            e.HasOne(p => p.SplitExpense).WithMany(x => x.Participants)
                .HasForeignKey(p => p.SplitExpenseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.SplitGroupMember).WithMany(m => m.OwedExpenses)
                .HasForeignKey(p => p.SplitGroupMemberId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SplitSettlement>(e =>
        {
            e.ToTable("SplitSettlements", "split");
            e.HasOne(s => s.SplitGroup).WithMany(g => g.Settlements)
                .HasForeignKey(s => s.SplitGroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.FromMember).WithMany()
                .HasForeignKey(s => s.FromMemberId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(s => s.ToMember).WithMany()
                .HasForeignKey(s => s.ToMemberId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SplitActivity>(e =>
        {
            e.ToTable("SplitActivities", "split");
            e.HasIndex(a => new { a.SplitGroupId, a.Id });
            e.HasOne(a => a.SplitGroup).WithMany()
                .HasForeignKey(a => a.SplitGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SplitRecurringExpense>(e =>
        {
            e.ToTable("SplitRecurringExpenses", "split");
            e.Property(r => r.Amount).HasColumnType("numeric(18,2)");
            e.HasIndex(r => new { r.IsActive, r.NextRunDate });
            e.HasIndex(r => r.SplitGroupId);
            e.HasOne(r => r.SplitGroup).WithMany()
                .HasForeignKey(r => r.SplitGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SplitGroupInvite>(e =>
        {
            e.ToTable("SplitGroupInvites", "split");
            e.HasIndex(i => i.TokenHash).IsUnique();
            e.HasOne(i => i.SplitGroup).WithMany()
                .HasForeignKey(i => i.SplitGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        // --- Budget Configuration ---
        builder.Entity<Budget>()
            .Property(b => b.Amount)
            .HasColumnType("numeric(18,2)");

        builder.Entity<Budget>()
            .HasOne(b => b.User)
            .WithMany()
            .HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<Budget>()
            .HasOne(b => b.TransactionCategory)
            .WithMany()
            .HasForeignKey(b => b.TransactionCategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<Budget>()
            .HasIndex(b => new { b.UserId, b.TransactionCategoryId });

        builder.Entity<ReminderLog>(e =>
        {
            e.ToTable("ReminderLogs");
            e.Property(x => x.RefKey).HasMaxLength(60);
            e.Property(x => x.DueDate).HasColumnType("date");
            e.HasIndex(x => new { x.UserId, x.RefKey, x.DueDate }).IsUnique();
        });

        builder.Entity<TransactionRule>(e =>
        {
            e.ToTable("TransactionRules", "transactions");
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.MatchText).HasMaxLength(120);
            e.Property(x => x.MinAmount).HasColumnType("numeric(18,2)");
            e.Property(x => x.MaxAmount).HasColumnType("numeric(18,2)");
            e.HasIndex(x => new { x.UserId, x.Priority });
        });

        builder.Entity<UserModuleSetting>(e =>
        {
            e.ToTable("UserModuleSettings");
            e.Property(x => x.Module).HasMaxLength(40);
            e.HasIndex(x => new { x.UserId, x.Module }).IsUnique();
        });

        builder.Entity<BudgetAlertEvent>(e =>
        {
            e.ToTable("BudgetAlertEvents");
            e.Property(x => x.PercentUsed).HasColumnType("numeric(9,2)");
            e.Property(x => x.SpentAmount).HasColumnType("numeric(18,2)");
            e.Property(x => x.BudgetAmount).HasColumnType("numeric(18,2)");
            e.Property(x => x.CategoryName).HasMaxLength(200);
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
        });
        
        builder.Entity<Budget>()
            .ToTable(b => b.HasCheckConstraint("CK_Budget_Amount", "\"Amount\" > 0"));

        // --- Recurring Transaction Configuration ---
        builder.Entity<RecurringTransaction>(e =>
        {
            e.ToTable("RecurringTransactions", "transactions");
            
            e.Property(rt => rt.Amount)
                .HasColumnType("numeric(18,2)");

            e.HasOne(rt => rt.Account)
                .WithMany()
                .HasForeignKey(rt => rt.AccountId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(rt => rt.TransactionCategory)
                .WithMany()
                .HasForeignKey(rt => rt.TransactionCategoryId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(rt => rt.LinkedLoanAccount)
                .WithMany()
                .HasForeignKey(rt => rt.LinkedLoanAccountId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(rt => rt.LinkedInvestmentAccount)
                .WithMany()
                .HasForeignKey(rt => rt.LinkedInvestmentAccountId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(rt => new { rt.UserId, rt.NextProcessDate, rt.IsActive });
            
            e.ToTable(tb => tb.HasCheckConstraint("CK_RecurringTransaction_Amount_Positive", "\"Amount\" > 0"));
        });

        // --- Subscription Configuration ---
        builder.Entity<Subscription>(e =>
        {
            e.ToTable("Subscriptions", "transactions");

            e.HasOne(s => s.RecurringTransaction)
                .WithOne(rt => rt.Subscription)
                .HasForeignKey<Subscription>(s => s.RecurringTransactionId)
                .OnDelete(DeleteBehavior.Cascade);
                
            e.HasIndex(s => new { s.UserId, s.Name }).IsUnique();
        });

        // --- ISSUE SCHEMA ---
        builder.Entity<IssueDiagnostic>(e =>
        {
            e.ToTable("IssueDiagnostics");
            e.HasIndex(d => d.IssueId);
            e.HasOne<Issue>().WithMany().HasForeignKey(d => d.IssueId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Issue>(e =>
        {
            e.ToTable("Issues");
            e.HasOne(i => i.Category).WithMany().HasForeignKey(i => i.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(i => i.Subcategory).WithMany().HasForeignKey(i => i.SubcategoryId).OnDelete(DeleteBehavior.Restrict);
            
            // Enum → string conversions for backward compatibility with existing data
            e.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(i => i.Severity).HasConversion<string>().HasMaxLength(20);
            e.Property(i => i.Frequency).HasConversion<string>().HasMaxLength(20);
            e.Property(i => i.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(i => i.Type).HasConversion<string>().HasMaxLength(20);

            // Performance indexes
            e.HasIndex(i => i.Status);
            e.HasIndex(i => i.PainScore);
            e.HasIndex(i => i.PainVelocity);
            e.HasIndex(i => i.CreatedAt);
            e.HasIndex(i => i.Type);
            e.HasIndex(i => i.CategoryId);
            e.HasIndex(i => i.CreatorUserId);
            e.HasIndex(i => new { i.Status, i.PainScore }); // Composite for sorted listing
            e.HasIndex(i => new { i.Status, i.PainVelocity }); // Composite for sorted listing by velocity
        });

        builder.Entity<IssueTaxonomy>(e =>
        {
            e.ToTable("IssueTaxonomies");
            e.HasOne(t => t.Parent).WithMany(p => p.Children).HasForeignKey(t => t.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<IssueComment>(e =>
        {
            e.ToTable("IssueComments");
            e.HasOne(c => c.Issue).WithMany(i => i.Comments).HasForeignKey(c => c.IssueId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.ParentComment).WithMany(p => p.Replies).HasForeignKey(c => c.ParentCommentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<IssueVote>(e =>
        {
            e.ToTable("IssueVotes");
            e.HasKey(v => new { v.IssueId, v.UserId });
        });

        builder.Entity<CommentVote>(e =>
        {
            e.ToTable("CommentVotes");
            e.HasKey(v => new { v.CommentId, v.UserId });
        });

        // --- Phase 2: Labels ---
        builder.Entity<IssueLabel>(e =>
        {
            e.ToTable("IssueLabels");
            e.HasIndex(l => l.Name).IsUnique();
        });

        builder.Entity<IssueLabelAssignment>(e =>
        {
            e.ToTable("IssueLabelAssignments");
            e.HasKey(la => new { la.IssueId, la.LabelId });
            e.HasOne(la => la.Issue).WithMany(i => i.Labels).HasForeignKey(la => la.IssueId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(la => la.Label).WithMany(l => l.Issues).HasForeignKey(la => la.LabelId).OnDelete(DeleteBehavior.Cascade);
        });

        // --- Phase 2: Milestones ---
        builder.Entity<IssueMilestone>(e =>
        {
            e.ToTable("IssueMilestones");
        });

        builder.Entity<Issue>()
            .HasOne(i => i.Milestone)
            .WithMany(m => m.Issues)
            .HasForeignKey(i => i.MilestoneId)
            .OnDelete(DeleteBehavior.SetNull);

        // --- Phase 2: Assignees ---
        builder.Entity<IssueAssignee>(e =>
        {
            e.ToTable("IssueAssignees");
            e.HasKey(a => new { a.IssueId, a.UserId });
            e.HasOne(a => a.Issue).WithMany(i => i.Assignees).HasForeignKey(a => a.IssueId).OnDelete(DeleteBehavior.Cascade);
        });

        // --- Phase 2: Comment Reactions ---
        builder.Entity<CommentReaction>(e =>
        {
            e.ToTable("CommentReactions");
            e.HasKey(r => new { r.CommentId, r.UserId, r.Emoji });
            e.HasOne(r => r.Comment).WithMany(c => c.Reactions).HasForeignKey(r => r.CommentId).OnDelete(DeleteBehavior.Cascade);
        });
        // --- Phase 3: Attachments ---
        builder.Entity<IssueAttachment>(e =>
        {
            e.ToTable("IssueAttachments");
            e.HasOne(a => a.Issue).WithMany(i => i.Attachments).HasForeignKey(a => a.IssueId).OnDelete(DeleteBehavior.Cascade);
        });

        // --- Phase 3: Gamification ---
        builder.Entity<UserGamificationProfile>(e =>
        {
            e.ToTable("UserGamificationProfiles");
            e.HasKey(g => g.UserId);
        });

        builder.Entity<Badge>(e =>
        {
            e.ToTable("Badges");
            e.HasIndex(b => b.Name).IsUnique();
        });

        builder.Entity<UserBadge>(e =>
        {
            e.ToTable("UserBadges");
            e.HasKey(ub => new { ub.UserId, ub.BadgeId });
            e.HasOne(ub => ub.Badge).WithMany().HasForeignKey(ub => ub.BadgeId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<IssueStatusHistory>(e =>
        {
            e.ToTable("IssueStatusHistories");
            e.HasOne(h => h.Issue)
             .WithMany(i => i.StatusHistory)
             .HasForeignKey(h => h.IssueId)
             .OnDelete(DeleteBehavior.Cascade);
            
            // Enum → string conversions
            e.Property(h => h.OldStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(h => h.NewStatus).HasConversion<string>().HasMaxLength(20);
        });

        // --- IssueComment performance indexes and conversions ---
        builder.Entity<IssueComment>(e =>
        {
            e.HasIndex(c => c.IssueId);
            e.HasIndex(c => c.ParentCommentId);
            e.Property(c => c.Type).HasConversion<string>().HasMaxLength(20);
        });

        // --- Issue Relations ---
        builder.Entity<IssueRelation>(e =>
        {
            e.ToTable("IssueRelations");
            e.HasOne(r => r.Issue)
             .WithMany(i => i.Relations)
             .HasForeignKey(r => r.IssueId)
             .OnDelete(DeleteBehavior.Cascade);
             
            e.HasOne(r => r.TargetIssue)
             .WithMany()
             .HasForeignKey(r => r.TargetIssueId)
             .OnDelete(DeleteBehavior.Cascade);
             
            e.Property(r => r.RelationType).HasConversion<string>().HasMaxLength(20);
            
            e.HasIndex(r => new { r.IssueId, r.TargetIssueId, r.RelationType }).IsUnique();
        });

        // --- Issue Activities ---
        builder.Entity<IssueActivity>(e =>
        {
            e.ToTable("IssueActivities");
            e.HasOne(a => a.Issue)
             .WithMany()
             .HasForeignKey(a => a.IssueId)
             .OnDelete(DeleteBehavior.Cascade);
             
            e.HasIndex(a => a.IssueId);
            e.HasIndex(a => a.CreatedAt);
        });

        builder.Entity<SavingsBucket>(e =>
        {
            e.ToTable("SavingsBuckets", "accounts");
            e.HasIndex(b => b.AccountId);
            e.HasOne(b => b.Account)
                .WithMany()
                .HasForeignKey(b => b.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Merchant>(e =>
        {
            e.ToTable("Merchants", "transactions");
            e.HasIndex(m => new { m.UserId, m.Name }).IsUnique();
        });
        builder.Entity<MerchantAlias>(e =>
        {
            e.ToTable("MerchantAliases", "transactions");
            e.HasOne(a => a.Merchant)
                .WithMany(m => m.Aliases)
                .HasForeignKey(a => a.MerchantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Goal>(e =>
        {
            e.ToTable("Goals", "accounts");
            e.HasIndex(g => g.UserId);
            e.HasOne(g => g.SavingsBucket)
                .WithMany()
                .HasForeignKey(g => g.SavingsBucketId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(g => g.LinkedAccount)
                .WithMany()
                .HasForeignKey(g => g.LinkedAccountId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Attachment>(e =>
        {
            e.ToTable("Attachments", "accounts");
            e.HasIndex(a => new { a.EntityType, a.EntityId });
            e.HasIndex(a => a.UserId);
        });

        builder.Entity<InsurancePolicy>(e =>
        {
            e.ToTable("InsurancePolicies", "accounts");
            e.HasIndex(p => p.UserId);
            e.HasOne<Account>().WithMany().HasForeignKey(p => p.PayFromAccountId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<RecurringTransaction>().WithMany().HasForeignKey(p => p.RecurringTransactionId).OnDelete(DeleteBehavior.SetNull);
            e.Property(p => p.SumAssured).HasColumnType("numeric(18,2)");
            e.Property(p => p.Premium).HasColumnType("numeric(18,2)");
            e.Property(p => p.StartDate).HasColumnType("date");
            e.Property(p => p.NextDueDate).HasColumnType("date");
            e.Property(p => p.ExpiryDate).HasColumnType("date");
            e.Property(p => p.WaitingPeriodEnds).HasColumnType("date");
        });

        builder.Entity<CreditCardPayment>(e =>
        {
            e.ToTable("CreditCardPayments", "accounts");
            e.HasIndex(p => p.CreditCardAccountId);
            e.HasIndex(p => p.CreditCardBillId);
            e.HasOne<Account>()
                .WithMany()
                .HasForeignKey(p => p.CreditCardAccountId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Account>()
                .WithMany()
                .HasForeignKey(p => p.PayingAccountId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.CreditCardBill)
                .WithMany()
                .HasForeignKey(p => p.CreditCardBillId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<CreditCardRewardPoints>(e =>
        {
            e.ToTable("CreditCardRewardPoints", "accounts");
            e.HasIndex(r => r.CreditCardAccountId);
            e.HasIndex(r => r.CreditCardBillId);
            e.HasIndex(r => r.ExpiryDate); // the auto-expiry worker queries on this
            e.HasOne(r => r.CreditCardAccount)
                .WithMany()
                .HasForeignKey(r => r.CreditCardAccountId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.CreditCardBill)
                .WithMany()
                .HasForeignKey(r => r.CreditCardBillId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MoneyRitual>(e =>
        {
            e.ToTable("MoneyRituals", "accounts");
            e.Property(r => r.Name).HasMaxLength(100);
            e.Property(r => r.Description).HasMaxLength(300);
            e.Property(r => r.Icon).HasMaxLength(50);
            e.HasOne(r => r.SourceAccount)
                .WithMany()
                .HasForeignKey(r => r.SourceAccountId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasMany(r => r.Steps)
                .WithOne(s => s.Ritual)
                .HasForeignKey(s => s.RitualId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MoneyRitualStep>(e =>
        {
            e.ToTable("MoneyRitualSteps", "accounts");
            e.Property(s => s.Description).HasMaxLength(200);
            e.HasOne(s => s.SourceAccount)
                .WithMany()
                .HasForeignKey(s => s.SourceAccountId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(s => s.TargetAccount)
                .WithMany()
                .HasForeignKey(s => s.TargetAccountId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(s => s.TargetBucket)
                .WithMany()
                .HasForeignKey(s => s.TargetBucketId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<PaymentAppWalletLedgerEntry>(e =>
        {
            e.ToTable("PaymentAppWalletLedgerEntries", "accounts");
            e.Property(w => w.Source).HasMaxLength(64);
            e.Property(w => w.Notes).HasMaxLength(300);
            e.HasIndex(w => new { w.UserId, w.PaymentAppName });
            e.HasIndex(w => w.CreditCardPaymentId);
            e.HasOne(w => w.CreditCardPayment)
                .WithMany()
                .HasForeignKey(w => w.CreditCardPaymentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CashbackWalletProfile>(e =>
        {
            e.ToTable("CashbackWalletProfiles", "accounts");
            e.Property(p => p.PaymentAppName).HasMaxLength(100);
            e.Property(p => p.PointsToRupeeRatio).HasColumnType("numeric(10,4)");
            e.Property(p => p.MinBillAmount).HasColumnType("numeric(18,2)");
            e.Property(p => p.MaxRedemptionAmount).HasColumnType("numeric(18,2)");
            e.Property(p => p.MaxRedemptionPercent).HasColumnType("numeric(5,2)");
            e.Property(p => p.ConvenienceFee).HasColumnType("numeric(18,2)");
            e.Property(p => p.ExpectedNewCashbackPercent).HasColumnType("numeric(5,2)");
            e.Property(p => p.EligibleCategories).HasMaxLength(300);
            e.Property(p => p.Notes).HasMaxLength(500);
            e.HasIndex(p => new { p.UserId, p.PaymentAppName }).IsUnique();
        });

        builder.Entity<BlogPost>(e =>
        {
            e.ToTable("BlogPosts", "accounts");
            e.HasIndex(b => b.Slug).IsUnique();
        });

        builder.Entity<BlogImage>(e =>
        {
            e.ToTable("BlogImages", "accounts");
        });

        // Release notes are written by Flyway migrations; the app only reads them.
        builder.Entity<ReleaseNote>(e =>
        {
            e.ToTable("ReleaseNotes", "accounts");
            e.HasIndex(r => new { r.Stream, r.Version }).IsUnique();
            e.HasMany(r => r.Items).WithOne().HasForeignKey(i => i.ReleaseNoteId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<ReleaseNoteItem>(e =>
        {
            e.ToTable("ReleaseNoteItems", "accounts");
        });
    }
}
