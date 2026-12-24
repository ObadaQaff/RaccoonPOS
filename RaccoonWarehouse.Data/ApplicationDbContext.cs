using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data.Configurations;
using RaccoonWarehouse.Domain.Accounting.AccountOpeningBalances;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.Banks;
using RaccoonWarehouse.Domain.Accounting.JournalEntries;
using RaccoonWarehouse.Domain.Accounting.Operations;
using RaccoonWarehouse.Domain.Accounting.Periods;
using RaccoonWarehouse.Domain.Accounting.RecurringJournals;
using RaccoonWarehouse.Domain.Accounting.TaxRates;
using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Branches;
using RaccoonWarehouse.Domain.Categories;
using RaccoonWarehouse.Domain.CustomerRequests;
using RaccoonWarehouse.Domain.CostCenters;
using RaccoonWarehouse.Domain.Currencies;
using RaccoonWarehouse.Domain.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.FinancialTransactions;
using RaccoonWarehouse.Domain.InvoiceLines;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Domain.Announcements;
using RaccoonWarehouse.Domain.LostCustomers;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Integration;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Domain.PurchaseOrders;
using RaccoonWarehouse.Domain.PurchaseRequests;
using RaccoonWarehouse.Domain.GoodsReceipts;
using RaccoonWarehouse.Domain.PurchaseInvoiceMatches;
using RaccoonWarehouse.Domain.SupplierPayments;
using RaccoonWarehouse.Domain.PurchaseReturns;
using RaccoonWarehouse.Domain.PurchaseControl;
using RaccoonWarehouse.Domain.Audit;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.POS;
using RaccoonWarehouse.Domain.Permissions;
using RaccoonWarehouse.Domain.Relations;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Domain.Stock;
using RaccoonWarehouse.Domain.StockAdjustments;
using RaccoonWarehouse.Domain.StockDocuments;
using RaccoonWarehouse.Domain.StockItems;
using RaccoonWarehouse.Domain.StockLots;
using RaccoonWarehouse.Domain.StockTransactions;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Vouchers;
using System.Linq.Expressions;
using DelegateEntity = RaccoonWarehouse.Domain.Delegates.Delegate;

namespace RaccoonWarehouse.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options) { }

        public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
        public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
        public DbSet<PurchaseRequest> PurchaseRequests => Set<PurchaseRequest>();
        public DbSet<PurchaseRequestLine> PurchaseRequestLines => Set<PurchaseRequestLine>();
        public DbSet<CustomerRequest> CustomerRequests => Set<CustomerRequest>();
        public DbSet<CustomerRequestLine> CustomerRequestLines => Set<CustomerRequestLine>();
        public DbSet<LostCustomer> LostCustomers => Set<LostCustomer>();
        public DbSet<Announcement> Announcements => Set<Announcement>();
        public DbSet<AnnouncementImage> AnnouncementImages => Set<AnnouncementImage>();
        public DbSet<AnnouncementRead> AnnouncementReads => Set<AnnouncementRead>();
        public DbSet<AnnouncementMedia> AnnouncementMedia => Set<AnnouncementMedia>();
        public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
        public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
        public DbSet<PurchaseInvoiceMatch> PurchaseInvoiceMatches => Set<PurchaseInvoiceMatch>();
        public DbSet<PurchaseInvoiceMatchLine> PurchaseInvoiceMatchLines => Set<PurchaseInvoiceMatchLine>();
        public DbSet<SupplierPaymentAllocation> SupplierPaymentAllocations => Set<SupplierPaymentAllocation>();
        public DbSet<SupplierAdvance> SupplierAdvances => Set<SupplierAdvance>();
        public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
        public DbSet<PurchaseReturnLine> PurchaseReturnLines => Set<PurchaseReturnLine>();
        public DbSet<PurchaseControlEntry> PurchaseControlEntries => Set<PurchaseControlEntry>();
        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
        public DbSet<AppSetting> AppSettings => Set<AppSetting>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.SalesRegion> SalesRegions => Set<RaccoonWarehouse.Domain.Delegates.SalesRegion>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateProfile> DelegateProfiles => Set<RaccoonWarehouse.Domain.Delegates.DelegateProfile>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateCustomer> DelegateCustomers => Set<RaccoonWarehouse.Domain.Delegates.DelegateCustomer>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateRegion> DelegateRegions => Set<RaccoonWarehouse.Domain.Delegates.DelegateRegion>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateOrder> DelegateOrders => Set<RaccoonWarehouse.Domain.Delegates.DelegateOrder>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateOrderLine> DelegateOrderLines => Set<RaccoonWarehouse.Domain.Delegates.DelegateOrderLine>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateCollection> DelegateCollections => Set<RaccoonWarehouse.Domain.Delegates.DelegateCollection>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateSettlement> DelegateSettlements => Set<RaccoonWarehouse.Domain.Delegates.DelegateSettlement>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateVisit> DelegateVisits => Set<RaccoonWarehouse.Domain.Delegates.DelegateVisit>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateReturn> DelegateReturns => Set<RaccoonWarehouse.Domain.Delegates.DelegateReturn>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateReturnLine> DelegateReturnLines => Set<RaccoonWarehouse.Domain.Delegates.DelegateReturnLine>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateVanMovement> DelegateVanMovements => Set<RaccoonWarehouse.Domain.Delegates.DelegateVanMovement>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateCommissionPlan> DelegateCommissionPlans => Set<RaccoonWarehouse.Domain.Delegates.DelegateCommissionPlan>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateCommissionRule> DelegateCommissionRules => Set<RaccoonWarehouse.Domain.Delegates.DelegateCommissionRule>();
        public DbSet<RaccoonWarehouse.Domain.Delegates.DelegateTarget> DelegateTargets => Set<RaccoonWarehouse.Domain.Delegates.DelegateTarget>();
        public DbSet<Account> Accounts => Set<Account>();
        public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
        public DbSet<JournalEntryLine> JournalEntryLines => Set<JournalEntryLine>();
        public DbSet<AccountingOperation> AccountingOperations => Set<AccountingOperation>();
        public DbSet<AccountingPostingMapping> AccountingPostingMappings => Set<AccountingPostingMapping>();
        public DbSet<RecurringJournal> RecurringJournals => Set<RecurringJournal>();
        public DbSet<RecurringJournalLine> RecurringJournalLines => Set<RecurringJournalLine>();
        public DbSet<FiscalYear> FiscalYears => Set<FiscalYear>();
        public DbSet<AccountingPeriod> AccountingPeriods => Set<AccountingPeriod>();
        public DbSet<AccountOpeningBalance> AccountOpeningBalances => Set<AccountOpeningBalance>();
        public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
        public DbSet<BankStatement> BankStatements => Set<BankStatement>();
        public DbSet<BankStatementLine> BankStatementLines => Set<BankStatementLine>();
        public DbSet<TaxRate> TaxRates => Set<TaxRate>();
        public DbSet<Branch> Branches => Set<Branch>();
        public DbSet<Employee> Employees => Set<Employee>();
        public DbSet<EmployeeBranchAssignment> EmployeeBranchAssignments => Set<EmployeeBranchAssignment>();
        public DbSet<ShiftTemplate> ShiftTemplates => Set<ShiftTemplate>();
        public DbSet<ShiftTemplateWorkingDay> ShiftTemplateWorkingDays => Set<ShiftTemplateWorkingDay>();
        public DbSet<EmployeeShiftAssignment> EmployeeShiftAssignments => Set<EmployeeShiftAssignment>();
        public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
        public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
        public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
        public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
        public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
        public DbSet<HrAdjustment> HrAdjustments => Set<HrAdjustment>();
        public DbSet<SocialSecurityRule> SocialSecurityRules => Set<SocialSecurityRule>();
        public DbSet<PayrollPeriod> PayrollPeriods => Set<PayrollPeriod>();
        public DbSet<EmployeePayroll> EmployeePayrolls => Set<EmployeePayroll>();
        public DbSet<EmployeePayrollLine> EmployeePayrollLines => Set<EmployeePayrollLine>();
        public DbSet<PayrollAttendanceReview> PayrollAttendanceReviews => Set<PayrollAttendanceReview>();
        public DbSet<PermissionGroup> PermissionGroups => Set<PermissionGroup>();
        public DbSet<PermissionGroupPermission> PermissionGroupPermissions => Set<PermissionGroupPermission>();
        public DbSet<UserPermissionGroup> UserPermissionGroups => Set<UserPermissionGroup>();
        public DbSet<PermissionGroupOperation> PermissionGroupOperations => Set<PermissionGroupOperation>();
        public DbSet<PermissionGroupLimit> PermissionGroupLimits => Set<PermissionGroupLimit>();
        public DbSet<CostCenter> CostCenters => Set<CostCenter>();
        public DbSet<Currency> Currencies => Set<Currency>();
        public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
        public DbSet<IntegrationInbox> IntegrationInbox => Set<IntegrationInbox>();
        public DbSet<InvoicePayment> InvoicePayments => Set<InvoicePayment>();
        public DbSet<InsuranceCompany> InsuranceCompanies => Set<InsuranceCompany>();
        public DbSet<InsuranceNetwork> InsuranceNetworks => Set<InsuranceNetwork>();
        public DbSet<InsuranceBeneficiaryCategory> InsuranceBeneficiaryCategories => Set<InsuranceBeneficiaryCategory>();
        public DbSet<InsuranceContract> InsuranceContracts => Set<InsuranceContract>();
        public DbSet<InsuranceContractVersion> InsuranceContractVersions => Set<InsuranceContractVersion>();
        public DbSet<InsurancePlan> InsurancePlans => Set<InsurancePlan>();
        public DbSet<InsuranceCoverageRule> InsuranceCoverageRules => Set<InsuranceCoverageRule>();
        public DbSet<InsuranceExclusion> InsuranceExclusions => Set<InsuranceExclusion>();
        public DbSet<InsuranceMemberPolicy> InsuranceMemberPolicies => Set<InsuranceMemberPolicy>();
        public DbSet<InsuranceEligibilityCheck> InsuranceEligibilityChecks => Set<InsuranceEligibilityCheck>();
        public DbSet<InsuranceInvoiceCoverage> InsuranceInvoiceCoverages => Set<InsuranceInvoiceCoverage>();
        public DbSet<InsuranceInvoiceCoverageLine> InsuranceInvoiceCoverageLines => Set<InsuranceInvoiceCoverageLine>();
        public DbSet<InsuranceClaimBatch> InsuranceClaimBatches => Set<InsuranceClaimBatch>();
        public DbSet<InsuranceClaim> InsuranceClaims => Set<InsuranceClaim>();
        public DbSet<InsuranceClaimLine> InsuranceClaimLines => Set<InsuranceClaimLine>();
        public DbSet<InsuranceClaimAdjustment> InsuranceClaimAdjustments => Set<InsuranceClaimAdjustment>();
        public DbSet<InsuranceClaimPayment> InsuranceClaimPayments => Set<InsuranceClaimPayment>();
        public DbSet<InsuranceClaimPaymentAllocation> InsuranceClaimPaymentAllocations => Set<InsuranceClaimPaymentAllocation>();
        public DbSet<InsurancePreAuthorization> InsurancePreAuthorizations => Set<InsurancePreAuthorization>();
        public DbSet<InsurancePreAuthorizationLine> InsurancePreAuthorizationLines => Set<InsurancePreAuthorizationLine>();
        public DbSet<InsuranceAttachment> InsuranceAttachments => Set<InsuranceAttachment>();

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            if (!optionsBuilder.IsConfigured)
            {
                optionsBuilder.UseSqlServer(DatabaseConnectionStringProvider.GetConnectionString());
            }
        }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder
                .Properties<decimal>()
                .HavePrecision(18, 6);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            GoalsTasksConfiguration.Configure(modelBuilder);
            modelBuilder.ApplyConfiguration(new CategoryConfiguration());
            modelBuilder.ApplyConfiguration(new AccountConfiguration());
            modelBuilder.ApplyConfiguration(new IntegrationInboxConfiguration());
            modelBuilder.ApplyConfiguration(new AccountingOperationConfiguration());
            modelBuilder.ApplyConfiguration(new AccountingPostingMappingConfiguration());

            var assembly = typeof(BaseEntity).Assembly;
            var entityTypes = assembly.GetTypes()
                .Where(t => t.IsSubclassOf(typeof(BaseEntity)));

            foreach (var type in entityTypes)
            {
                modelBuilder.Entity(type);
            }

            modelBuilder.HasSequence<int>("UserNumberSequence", "dbo")
                .StartsAt(1)
                .IncrementsBy(1);
            modelBuilder.Entity<User>()
                .Property(x => x.UserNumber)
                .ValueGeneratedOnAdd()
                .HasDefaultValueSql("NEXT VALUE FOR dbo.UserNumberSequence");
            modelBuilder.Entity<User>()
                .HasIndex(x => x.UserNumber)
                .IsUnique();

            // At most one active (Open = 0 / Closing = 3) cashier session per cashier and per employee.
            modelBuilder.Entity<RaccoonWarehouse.Domain.Cashiers.CashierSession>().HasIndex(x => x.CashierId, "UX_CashierSession_CashierId_Active").IsUnique().HasFilter("[Status] IN (0, 3)");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Cashiers.CashierSession>().HasIndex(x => x.EmployeeId, "UX_CashierSession_EmployeeId_Active").IsUnique().HasFilter("[EmployeeId] IS NOT NULL AND [Status] IN (0, 3)");
            modelBuilder.Entity<Employee>().ToTable("Employees");
            modelBuilder.Entity<EmployeeBranchAssignment>().ToTable("EmployeeBranchAssignments");
            modelBuilder.Entity<ShiftTemplate>().ToTable("ShiftTemplates");
            modelBuilder.Entity<ShiftTemplateWorkingDay>().ToTable("ShiftTemplateWorkingDays");
            modelBuilder.Entity<EmployeeShiftAssignment>().ToTable("EmployeeShiftAssignments");
            modelBuilder.Entity<Employee>().HasIndex(x => x.PhoneNumber);
            modelBuilder.Entity<Employee>().HasIndex(x => x.FullName);
            modelBuilder.Entity<Employee>().HasIndex(x => x.NationalId).IsUnique().HasFilter("[NationalId] IS NOT NULL");
            modelBuilder.Entity<Employee>().HasIndex(x => x.UserId).IsUnique().HasFilter("[UserId] IS NOT NULL");
            modelBuilder.Entity<Employee>().HasOne(x => x.PrimaryBranch).WithMany().HasForeignKey(x => x.PrimaryBranchId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Employee>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<EmployeeBranchAssignment>().HasIndex(x => new { x.EmployeeId, x.BranchId, x.StartDate });
            modelBuilder.Entity<EmployeeBranchAssignment>().HasOne(x => x.Employee).WithMany(x => x.BranchAssignments).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<EmployeeBranchAssignment>().HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ShiftTemplate>().HasIndex(x => x.Name).IsUnique();
            modelBuilder.Entity<ShiftTemplateWorkingDay>().HasIndex(x => new { x.ShiftTemplateId, x.DayOfWeek }).IsUnique();
            modelBuilder.Entity<ShiftTemplateWorkingDay>().HasOne(x => x.ShiftTemplate).WithMany(x => x.WorkingDays).HasForeignKey(x => x.ShiftTemplateId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<EmployeeShiftAssignment>().HasIndex(x => new { x.EmployeeId, x.DayOfWeek, x.StartDate });
            modelBuilder.Entity<EmployeeShiftAssignment>().HasOne(x => x.Employee).WithMany(x => x.ShiftAssignments).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<EmployeeShiftAssignment>().HasOne(x => x.ShiftTemplate).WithMany(x => x.Assignments).HasForeignKey(x => x.ShiftTemplateId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<AttendanceRecord>().ToTable("AttendanceRecords");
            modelBuilder.Entity<LeaveType>().ToTable("LeaveTypes");
            modelBuilder.Entity<LeaveRequest>().ToTable("LeaveRequests");
            modelBuilder.Entity<LeaveBalance>().ToTable("LeaveBalances");
            modelBuilder.Entity<HrAdjustment>().ToTable("HrAdjustments");
            modelBuilder.Entity<SocialSecurityRule>().ToTable("SocialSecurityRules");
            modelBuilder.Entity<PublicHoliday>().ToTable("PublicHolidays");
            modelBuilder.Entity<PublicHoliday>().HasIndex(x => new { x.StartDate, x.EndDate });
            modelBuilder.Entity<AttendanceRecord>().HasIndex(x => new { x.EmployeeId, x.WorkDate }); // several records per day: logout ends a record, the next login opens a new one
            modelBuilder.Entity<LeaveRequest>().HasIndex(x => new { x.EmployeeId, x.StartDate, x.EndDate });
            modelBuilder.Entity<LeaveBalance>().HasIndex(x => new { x.EmployeeId, x.LeaveTypeId, x.Year }).IsUnique();
            modelBuilder.Entity<HrAdjustment>().HasIndex(x => new { x.EmployeeId, x.PeriodMonth, x.Type });
            modelBuilder.Entity<SocialSecurityRule>().HasIndex(x => new { x.EffectiveFrom, x.EffectiveTo });
            modelBuilder.Entity<AttendanceRecord>().HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<LeaveRequest>().HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<LeaveRequest>().HasOne(x => x.LeaveType).WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<LeaveBalance>().HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<LeaveBalance>().HasOne(x => x.LeaveType).WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<HrAdjustment>().HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PayrollAttendanceReview>().ToTable("PayrollAttendanceReviews");
            modelBuilder.Entity<PayrollAttendanceReview>().HasIndex(x => new { x.EmployeeId, x.PeriodMonth }).IsUnique();
            modelBuilder.Entity<PayrollAttendanceReview>().HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PermissionGroup>().ToTable("PermissionGroups");
            modelBuilder.Entity<PermissionGroupPermission>().ToTable("PermissionGroupPermissions");
            modelBuilder.Entity<UserPermissionGroup>().ToTable("UserPermissionGroups");
            modelBuilder.Entity<PermissionGroup>().HasIndex(x => x.Name).IsUnique();
            modelBuilder.Entity<PermissionGroupPermission>().HasIndex(x => new { x.PermissionGroupId, x.AreaKey }).IsUnique();
            modelBuilder.Entity<UserPermissionGroup>().HasIndex(x => new { x.UserId, x.PermissionGroupId }).IsUnique();
            modelBuilder.Entity<PermissionGroupPermission>().HasOne(x => x.PermissionGroup).WithMany(x => x.Permissions).HasForeignKey(x => x.PermissionGroupId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<UserPermissionGroup>().HasOne(x => x.PermissionGroup).WithMany(x => x.Users).HasForeignKey(x => x.PermissionGroupId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<UserPermissionGroup>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PermissionGroupOperation>().ToTable("PermissionGroupOperations");
            modelBuilder.Entity<PermissionGroupOperation>().Property(x => x.AreaKey).HasMaxLength(128);
            modelBuilder.Entity<PermissionGroupOperation>().HasIndex(x => new { x.PermissionGroupId, x.AreaKey, x.Operation }).IsUnique();
            modelBuilder.Entity<PermissionGroupOperation>().HasOne(x => x.PermissionGroup).WithMany(x => x.Operations).HasForeignKey(x => x.PermissionGroupId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<LostCustomer>().Property(x => x.CustomerName).HasMaxLength(200);
            modelBuilder.Entity<LostCustomer>().Property(x => x.CustomerPhone).HasMaxLength(50);
            modelBuilder.Entity<LostCustomer>().Property(x => x.StatusUpdatedByName).HasMaxLength(200);
            modelBuilder.Entity<Announcement>().Property(x => x.Title).HasMaxLength(200);
            modelBuilder.Entity<Announcement>().Property(x => x.FeaturedName).HasMaxLength(200);
            modelBuilder.Entity<Announcement>().Property(x => x.CreatedByName).HasMaxLength(200);
            modelBuilder.Entity<AnnouncementImage>().HasKey(x => x.AnnouncementId);
            modelBuilder.Entity<AnnouncementImage>().Property(x => x.AnnouncementId).ValueGeneratedNever();
            modelBuilder.Entity<AnnouncementRead>().Property(x => x.UserName).HasMaxLength(200);
            modelBuilder.Entity<AnnouncementRead>().HasIndex(x => new { x.AnnouncementId, x.UserId }).IsUnique();
            modelBuilder.Entity<Announcement>().Property(x => x.MediaExtension).HasMaxLength(10);
            modelBuilder.Entity<Announcement>().Property(x => x.MediaUrl).HasMaxLength(500);
            modelBuilder.Entity<AnnouncementMedia>().HasKey(x => x.AnnouncementId);
            modelBuilder.Entity<AnnouncementMedia>().Property(x => x.AnnouncementId).ValueGeneratedNever();
            modelBuilder.Entity<RaccoonWarehouse.Domain.Notifications.UserNotification>(notice =>
            {
                // USER_NOTIFICATIONS_DATABASE_UPDATE.sql
                notice.ToTable("UserNotifications");
                notice.Property(x => x.Category).HasMaxLength(40);
                notice.Property(x => x.Message).HasMaxLength(60);
                notice.Property(x => x.Title).HasMaxLength(200);
                notice.Property(x => x.EventKey).HasMaxLength(150);
                notice.HasIndex(x => new { x.RecipientUserId, x.EventKey }).IsUnique();
                notice.HasIndex(x => new { x.RecipientUserId, x.IsRead });
                notice.HasIndex(x => x.CreatedDate);
            });
            modelBuilder.Entity<PermissionGroupLimit>().ToTable("PermissionGroupLimits");
            modelBuilder.Entity<PermissionGroupLimit>().Property(x => x.AreaKey).HasMaxLength(128);
            modelBuilder.Entity<PermissionGroupLimit>().Property(x => x.LimitKey).HasMaxLength(64);
            modelBuilder.Entity<PermissionGroupLimit>().HasIndex(x => new { x.PermissionGroupId, x.AreaKey, x.LimitKey }).IsUnique();
            modelBuilder.Entity<PermissionGroupLimit>().HasOne(x => x.PermissionGroup).WithMany(x => x.Limits).HasForeignKey(x => x.PermissionGroupId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PurchaseOrder>()
                .HasIndex(x => x.OrderNumber)
                .IsUnique();

            modelBuilder.Entity<PurchaseOrderLine>()
                .HasOne(x => x.PurchaseOrder)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.PurchaseOrderId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PurchaseOrderLine>()
                .HasIndex(x => x.PurchaseRequestLineId);

            modelBuilder.Entity<PurchaseRequest>()
                .HasIndex(x => x.RequestNumber)
                .IsUnique();

            modelBuilder.Entity<PurchaseRequestLine>()
                .HasOne(x => x.PurchaseRequest)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.PurchaseRequestId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PurchaseRequestLine>()
                .HasIndex(x => new { x.PurchaseRequestId, x.ProductId, x.ProductUnitId })
                .IsUnique();

            modelBuilder.Entity<PurchaseRequestLine>()
                .Property(x => x.ItemName)
                .HasMaxLength(500);

            modelBuilder.Entity<PurchaseRequest>()
                .Property(x => x.RequesterName)
                .HasMaxLength(200);

            modelBuilder.Entity<PurchaseRequestLine>()
                .Property(x => x.Barcode)
                .HasMaxLength(100);

            modelBuilder.Entity<PurchaseRequestLine>()
                .Property(x => x.UnitName)
                .HasMaxLength(100);

            modelBuilder.Entity<PurchaseRequestLine>()
                .Property(x => x.SupplierName)
                .HasMaxLength(200);

            modelBuilder.Entity<GoodsReceipt>()
                .HasIndex(x => x.ReceiptNumber)
                .IsUnique();

            modelBuilder.Entity<GoodsReceiptLine>()
                .HasOne(x => x.GoodsReceipt)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.GoodsReceiptId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<GoodsReceiptLine>()
                .HasIndex(x => new { x.GoodsReceiptId, x.PurchaseOrderLineId });

            modelBuilder.Entity<PurchaseInvoiceMatch>()
                .HasIndex(x => x.InvoiceId)
                .IsUnique();

            modelBuilder.Entity<PurchaseInvoiceMatchLine>()
                .HasOne(x => x.PurchaseInvoiceMatch)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.PurchaseInvoiceMatchId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PurchaseInvoiceMatchLine>()
                .HasIndex(x => new { x.PurchaseInvoiceMatchId, x.InvoiceLineId })
                .IsUnique();

            modelBuilder.Entity<SupplierPaymentAllocation>()
                .HasIndex(x => new { x.VoucherId, x.InvoiceId })
                .IsUnique();

            modelBuilder.Entity<SupplierPaymentAllocation>()
                .HasIndex(x => x.InvoiceId);

            modelBuilder.Entity<SupplierAdvance>()
                .HasIndex(x => x.VoucherId)
                .IsUnique();

            modelBuilder.Entity<PurchaseReturn>()
                .HasIndex(x => x.ReturnNumber)
                .IsUnique();

            modelBuilder.Entity<PurchaseReturnLine>()
                .HasOne(x => x.PurchaseReturn)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.PurchaseReturnId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<AuditLog>()
                .HasIndex(x => new { x.CreatedDate, x.UserId });

            modelBuilder.Entity<AuditLog>()
                .Property(x => x.Action)
                .HasMaxLength(200)
                .IsRequired();

            modelBuilder.Entity<AuditLog>()
                .Property(x => x.EntityType)
                .HasMaxLength(200);

            modelBuilder.Entity<AppSetting>()
                .HasIndex(x => x.Key)
                .IsUnique();

            modelBuilder.Entity<InsuranceCompany>()
                .Property(x => x.ContractualDiscountPercent)
                .HasPrecision(18, 6)
                .HasDefaultValue(0m);
            modelBuilder.Entity<InsuranceCompany>()
                .HasIndex(x => x.Code)
                .IsUnique();
            modelBuilder.Entity<InsuranceNetwork>()
                .HasIndex(x => x.Code)
                .IsUnique();
            modelBuilder.Entity<InsuranceBeneficiaryCategory>()
                .HasIndex(x => x.Code)
                .IsUnique();
            modelBuilder.Entity<InsuranceContract>()
                .HasIndex(x => x.ContractNumber)
                .IsUnique();
            modelBuilder.Entity<InsuranceContractVersion>()
                .HasIndex(x => new { x.InsuranceContractId, x.VersionNumber })
                .IsUnique();
            modelBuilder.Entity<InsurancePlan>()
                .HasIndex(x => new { x.InsuranceContractId, x.Code })
                .IsUnique();
            modelBuilder.Entity<InsuranceMemberPolicy>()
                .HasIndex(x => new { x.InsuranceCompanyId, x.MemberNumber });
            modelBuilder.Entity<InsuranceEligibilityCheck>()
                .HasIndex(x => new { x.InsuranceMemberPolicyId, x.CheckedAt });
            modelBuilder.Entity<InsuranceInvoiceCoverage>()
                .HasIndex(x => x.InvoiceId)
                .IsUnique();
            modelBuilder.Entity<InsuranceInvoiceCoverageLine>()
                .HasIndex(x => new { x.InsuranceInvoiceCoverageId, x.InvoiceLineId })
                .IsUnique();
            modelBuilder.Entity<InsuranceClaim>()
                .HasIndex(x => x.ClaimNumber)
                .IsUnique();
            modelBuilder.Entity<InsuranceClaim>()
                .HasIndex(x => new { x.InsuranceCompanyId, x.Status, x.SubmissionDate });
            modelBuilder.Entity<InsuranceClaimLine>()
                .HasIndex(x => new { x.InsuranceClaimId, x.InvoiceLineId })
                .IsUnique();
            modelBuilder.Entity<InsuranceClaimPaymentAllocation>()
                .HasIndex(x => new { x.InsuranceClaimPaymentId, x.InsuranceClaimId })
                .IsUnique();
            modelBuilder.Entity<InsurancePreAuthorization>()
                .HasIndex(x => x.AuthorizationNumber)
                .IsUnique();
            modelBuilder.Entity<InsurancePreAuthorizationLine>()
                .HasIndex(x => new { x.InsurancePreAuthorizationId, x.ProductId })
                .IsUnique();
            modelBuilder.Entity<InsuranceAttachment>()
                .HasIndex(x => new { x.OwnerType, x.OwnerId });

            modelBuilder.Entity<JournalEntry>()
                .HasIndex(x => x.EntryNumber)
                .IsUnique();

            modelBuilder.Entity<JournalEntryLine>()
                .HasIndex(x => new { x.JournalEntryId, x.LineNumber })
                .IsUnique();

            modelBuilder.Entity<JournalEntryLine>()
                .HasOne(x => x.JournalEntry)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.JournalEntryId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<JournalEntryLine>()
                .HasOne(x => x.Account)
                .WithMany(x => x.JournalEntryLines)
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<RecurringJournal>()
                .HasIndex(x => x.NextRunDate);

            modelBuilder.Entity<RecurringJournalLine>()
                .HasOne(x => x.RecurringJournal)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.RecurringJournalId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<RecurringJournalLine>()
                .HasOne(x => x.Account)
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<RecurringJournalLine>()
                .HasOne(x => x.CostCenter)
                .WithMany()
                .HasForeignKey(x => x.CostCenterId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<FiscalYear>()
                .HasIndex(x => x.Code)
                .IsUnique();

            modelBuilder.Entity<AccountingPeriod>()
                .HasIndex(x => new { x.FiscalYearId, x.PeriodNumber })
                .IsUnique();

            modelBuilder.Entity<AccountingPeriod>()
                .HasOne(x => x.FiscalYear)
                .WithMany(x => x.AccountingPeriods)
                .HasForeignKey(x => x.FiscalYearId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<AccountOpeningBalance>()
                .HasIndex(x => new { x.FiscalYearId, x.AccountId, x.BranchId, x.CostCenterId, x.WarehouseId, x.PartyUserId });

            modelBuilder.Entity<AccountOpeningBalance>()
                .HasOne(x => x.FiscalYear)
                .WithMany()
                .HasForeignKey(x => x.FiscalYearId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<AccountOpeningBalance>()
                .HasOne(x => x.Account)
                .WithMany(x => x.OpeningBalances)
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<BankAccount>()
                .HasIndex(x => x.AccountNumber)
                .IsUnique();

            modelBuilder.Entity<BankAccount>()
                .HasOne(x => x.GlAccount)
                .WithMany()
                .HasForeignKey(x => x.GlAccountId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<BankAccount>()
                .HasOne(x => x.Currency)
                .WithMany()
                .HasForeignKey(x => x.CurrencyId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<BankStatement>()
                .HasIndex(x => new { x.BankAccountId, x.StatementDate });

            modelBuilder.Entity<BankStatement>()
                .HasOne(x => x.BankAccount)
                .WithMany(x => x.Statements)
                .HasForeignKey(x => x.BankAccountId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<BankStatementLine>()
                .HasIndex(x => new { x.BankStatementId, x.TransactionDate });

            modelBuilder.Entity<BankStatementLine>()
                .HasOne(x => x.BankStatement)
                .WithMany(x => x.Lines)
                .HasForeignKey(x => x.BankStatementId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<BankStatementLine>()
                .HasOne(x => x.MatchedJournalEntryLine)
                .WithMany()
                .HasForeignKey(x => x.MatchedJournalEntryLineId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<TaxRate>()
                .HasOne(x => x.TaxAccount)
                .WithMany()
                .HasForeignKey(x => x.TaxAccountId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<TaxRate>()
                .HasIndex(x => new { x.Name, x.TaxType });

            modelBuilder.Entity<JournalEntryLine>()
                .HasIndex(x => x.TaxRateId);

            modelBuilder.Entity<Branch>()
                .HasIndex(x => x.Code)
                .IsUnique();

            modelBuilder.Entity<CostCenter>()
                .HasIndex(x => x.Code)
                .IsUnique();

            modelBuilder.Entity<CostCenter>()
                .HasOne(x => x.ParentCostCenter)
                .WithMany(x => x.Children)
                .HasForeignKey(x => x.ParentCostCenterId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<Currency>()
                .HasIndex(x => x.Code)
                .IsUnique();

            modelBuilder.Entity<ExchangeRate>()
                .HasIndex(x => new { x.FromCurrencyId, x.ToCurrencyId, x.EffectiveDate });

            modelBuilder.Entity<ExchangeRate>()
                .HasOne(x => x.FromCurrency)
                .WithMany()
                .HasForeignKey(x => x.FromCurrencyId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<ExchangeRate>()
                .HasOne(x => x.ToCurrency)
                .WithMany()
                .HasForeignKey(x => x.ToCurrencyId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<DelegateEntity>()
                .HasIndex(x => x.Code)
                .IsUnique();

            modelBuilder.Entity<DelegateEntity>()
                .HasIndex(x => x.UserId)
                .IsUnique()
                .HasFilter("[UserId] IS NOT NULL");

            modelBuilder.Entity<Invoice>()
                .HasIndex(x => x.DelegateId);

            modelBuilder.Entity<Invoice>()
                .HasIndex(x => x.ReferenceNumber);

            modelBuilder.Entity<Invoice>()
                .HasIndex(x => x.DueDate);

            modelBuilder.Entity<Voucher>()
                .HasIndex(x => x.ReferenceNumber);

            modelBuilder.Entity<FinancialTransaction>()
                .HasIndex(x => new { x.SourceType, x.SourceId });

            modelBuilder.Entity<StockDocument>()
                .HasIndex(x => x.DocumentNumber)
                .IsUnique();

            modelBuilder.Entity<StockItem>()
                .HasIndex(x => new { x.StockDocumentId, x.LineNumber });

            modelBuilder.Entity<Stock>()
                .HasIndex(x => new { x.WarehouseId, x.ProductId, x.ProductUnitId });

            modelBuilder.Entity<StockTransaction>()
                .HasIndex(x => new { x.SourceType, x.SourceId });

            modelBuilder.Entity<StockTransaction>()
                .HasIndex(x => x.StockDocumentId);

            modelBuilder.Entity<DelegateEntity>()
                .HasOne(d => d.User)
                .WithOne(u => u.DelegateProfile)
                .HasForeignKey<DelegateEntity>(d => d.UserId)
                .OnDelete(DeleteBehavior.NoAction);

            // ---- Delegates phase 0: regions, templates, customer assignment, capabilities ----
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.SalesRegion>().ToTable("SalesRegions");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.SalesRegion>().HasIndex(x => x.Name, "UX_SalesRegions_Name").IsUnique().HasFilter("[IsDeleted] = 0");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateProfile>().ToTable("DelegateProfiles");

            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCustomer>().ToTable("DelegateCustomers");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCustomer>().HasIndex(x => new { x.DelegateId, x.CustomerId }, "UX_DelegateCustomers_DelegateId_CustomerId").IsUnique();
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCustomer>().HasIndex(x => x.CustomerId, "IX_DelegateCustomers_CustomerId");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCustomer>().HasOne(x => x.Delegate).WithMany(d => d.Customers).HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCustomer>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<DelegateEntity>().HasOne(d => d.Employee).WithMany().HasForeignKey(d => d.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<DelegateEntity>().HasIndex(d => d.EmployeeId, "UX_Delegate_EmployeeId").IsUnique().HasFilter("[EmployeeId] IS NOT NULL");
            modelBuilder.Entity<DelegateEntity>().HasOne(d => d.ExternalParty).WithMany().HasForeignKey(d => d.ExternalPartyId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<DelegateEntity>().HasOne(d => d.Profile).WithMany().HasForeignKey(d => d.ProfileId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<DelegateEntity>().HasOne(d => d.Region).WithMany().HasForeignKey(d => d.RegionId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<DelegateEntity>().HasIndex(d => d.RegionId, "IX_Delegate_RegionId");

            // ---- Zones + several regions per delegate + customer region (DELEGATES_REGIONS_DATABASE_UPDATE.sql) ----
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.SalesRegion>().HasIndex(x => x.ParentId, "IX_SalesRegions_ParentId");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateRegion>().ToTable("DelegateRegions");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateRegion>().HasIndex(x => new { x.DelegateId, x.RegionId }, "UX_DelegateRegions_DelegateId_RegionId").IsUnique();
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateRegion>().HasIndex(x => x.RegionId, "IX_DelegateRegions_RegionId");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateRegion>().HasOne(x => x.Delegate).WithMany(d => d.Regions).HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateRegion>().HasOne(x => x.Region).WithMany().HasForeignKey(x => x.RegionId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<DelegateEntity>().HasOne(d => d.VanWarehouse).WithMany().HasForeignKey(d => d.VanWarehouseId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<DelegateEntity>().HasIndex(d => d.VanWarehouseId, "IX_Delegate_VanWarehouseId");
            modelBuilder.Entity<DelegateEntity>().Property(d => d.VehiclePlate).HasMaxLength(50);
            modelBuilder.Entity<DelegateEntity>().HasOne(d => d.CommissionPlan).WithMany().HasForeignKey(d => d.CommissionPlanId).OnDelete(DeleteBehavior.NoAction);

            // ---- Delegates phases 1–5: field documents, van ledger, commissions (tables from DELEGATES_PHASES1_5_DATABASE_UPDATE.sql) ----
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateOrder>(e =>
            {
                e.ToTable("DelegateOrders");
                e.HasIndex(x => x.EventId, "UX_DelegateOrders_EventId").IsUnique();
                e.HasOne(x => x.Delegate).WithMany().HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.NoAction);
                e.HasOne(x => x.AssignedDistributor).WithMany().HasForeignKey(x => x.AssignedDistributorId).OnDelete(DeleteBehavior.NoAction);
                e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.NoAction);
                e.HasMany(x => x.Lines).WithOne(x => x.Order).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
                e.Property(x => x.Notes).HasMaxLength(1000);
                e.Property(x => x.DecisionNote).HasMaxLength(500);
                e.Property(x => x.DeliveryNote).HasMaxLength(500);
                e.Property(x => x.Latitude).HasPrecision(9, 6);
                e.Property(x => x.Longitude).HasPrecision(9, 6);
            });
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateOrderLine>().ToTable("DelegateOrderLines");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCollection>(e =>
            {
                e.ToTable("DelegateCollections");
                e.HasIndex(x => x.EventId, "UX_DelegateCollections_EventId").IsUnique();
                e.HasOne(x => x.Delegate).WithMany().HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.NoAction);
                e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.NoAction);
                e.Property(x => x.CheckNumber).HasMaxLength(50);
                e.Property(x => x.CheckBank).HasMaxLength(100);
                e.Property(x => x.Notes).HasMaxLength(500);
                e.Property(x => x.DecisionNote).HasMaxLength(500);
                e.Property(x => x.Latitude).HasPrecision(9, 6);
                e.Property(x => x.Longitude).HasPrecision(9, 6);
            });
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateSettlement>(e =>
            {
                e.ToTable("DelegateSettlements");
                e.HasOne(x => x.Delegate).WithMany().HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.NoAction);
                e.Property(x => x.SettlementDate).HasColumnType("date");
            });
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateVisit>(e =>
            {
                e.ToTable("DelegateVisits");
                e.HasIndex(x => x.EventId, "UX_DelegateVisits_EventId").IsUnique();
                e.HasOne(x => x.Delegate).WithMany().HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.NoAction);
                e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.NoAction);
                e.Property(x => x.Latitude).HasPrecision(9, 6);
                e.Property(x => x.Longitude).HasPrecision(9, 6);
            });
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateReturn>(e =>
            {
                e.ToTable("DelegateReturns");
                e.HasIndex(x => x.EventId, "UX_DelegateReturns_EventId").IsUnique();
                e.HasOne(x => x.Delegate).WithMany().HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.NoAction);
                e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.NoAction);
                e.HasMany(x => x.Lines).WithOne(x => x.Return).HasForeignKey(x => x.ReturnId).OnDelete(DeleteBehavior.Cascade);
                e.Property(x => x.Reason).HasMaxLength(500);
            });
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateReturnLine>().ToTable("DelegateReturnLines");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateVanMovement>().ToTable("DelegateVanMovements");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCommissionPlan>(e =>
            {
                e.ToTable("DelegateCommissionPlans");
                e.HasMany(x => x.Rules).WithOne(x => x.Plan).HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateCommissionRule>().ToTable("DelegateCommissionRules");
            modelBuilder.Entity<RaccoonWarehouse.Domain.Delegates.DelegateTarget>(e =>
            {
                e.ToTable("DelegateTargets");
                e.HasIndex(x => new { x.DelegateId, x.Year, x.Month }, "UX_DelegateTargets_Period").IsUnique();
                e.HasOne(x => x.Delegate).WithMany().HasForeignKey(x => x.DelegateId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Invoice>()
                .HasOne(i => i.Delegate)
                .WithMany(d => d.Invoices)
                .HasForeignKey(i => i.DelegateId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<Invoice>()
                .HasIndex(i => new { i.InvoiceType, i.CreatedDate, i.Id });

            modelBuilder.Entity<InvoiceLine>().Property(x => x.BonusRatio).HasMaxLength(40);
            modelBuilder.Entity<InvoiceLine>().HasIndex(x => x.SourcePurchaseLineId);
            modelBuilder.Entity<StockLot>().HasIndex(x => x.SourcePurchaseLineId);

            modelBuilder.Entity<InvoiceLine>()
                .HasOne(il => il.Invoice)
                .WithMany(i => i.InvoiceLines)
                .HasForeignKey(il => il.InvoiceId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<InvoicePayment>()
                .HasOne(payment => payment.Invoice)
                .WithMany(invoice => invoice.Payments)
                .HasForeignKey(payment => payment.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<InvoicePayment>()
                .HasIndex(payment => payment.InvoiceId);

            modelBuilder.Entity<InvoiceLine>()
                .HasOne(il => il.Product)
                .WithMany()
                .HasForeignKey(il => il.ProductId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<InvoiceLine>()
                .HasOne(il => il.ProductUnit)
                .WithMany()
                .HasForeignKey(il => il.ProductUnitId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<StockItem>()
                .HasOne(si => si.StockDocument)
                .WithMany(sd => sd.Items)
                .HasForeignKey(si => si.StockDocumentId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<StockTransaction>()
                .HasOne(st => st.Invoice)
                .WithMany()
                .HasForeignKey(st => st.InvoiceId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<StockTransaction>()
                .HasOne(st => st.Voucher)
                .WithMany()
                .HasForeignKey(st => st.VoucherId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<StockLot>()
                .HasOne(x => x.ReplacesStockLot)
                .WithOne(x => x.ReplacedByStockLot)
                .HasForeignKey<StockLot>(x => x.ReplacesStockLotId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<StockAdjustment>()
                .HasOne(x => x.StockLot)
                .WithMany(x => x.StockAdjustments)
                .HasForeignKey(x => x.StockLotId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<StockAdjustment>()
                .HasOne(x => x.NewStockLot)
                .WithMany()
                .HasForeignKey(x => x.NewStockLotId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<ProductUnit>()
                .HasOne(pu => pu.Product)
                .WithMany(p => p.ProductUnits)
                .HasForeignKey(pu => pu.ProductId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<ProductUnitBarcode>()
                .HasOne(barcode => barcode.ProductUnit)
                .WithMany(unit => unit.Barcodes)
                .HasForeignKey(barcode => barcode.ProductUnitId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<ProductUnitBarcode>().Property(barcode => barcode.Barcode).HasMaxLength(100).IsRequired();
            modelBuilder.Entity<ProductUnitBarcode>().Property(barcode => barcode.NormalizedBarcode).HasMaxLength(100).IsRequired();

            // POS search indexes: keep name/supplier/barcode lookups and stock
            // summary aggregation efficient for large product catalogs.
            modelBuilder.Entity<Product>().HasIndex(product => product.ITEMCODE);
            modelBuilder.Entity<Product>().HasIndex(product => product.Name);
            modelBuilder.Entity<Product>().HasIndex(product => product.SupplierId);
            modelBuilder.Entity<ProductUnit>().HasIndex(productUnit => productUnit.AlternateBarcode);
            modelBuilder.Entity<ProductUnit>().HasIndex(productUnit => new { productUnit.ProductId, productUnit.AlternateBarcode });
            modelBuilder.Entity<ProductUnitBarcode>().HasIndex(barcode => barcode.NormalizedBarcode).IsUnique();
            modelBuilder.Entity<ProductUnitBarcode>().HasIndex(barcode => new { barcode.ProductUnitId, barcode.NormalizedBarcode }).IsUnique();
            modelBuilder.Entity<StockLot>().HasIndex(stockLot => new
            {
                stockLot.ProductId,
                stockLot.Status,
                stockLot.RemainingQuantity
            });
            modelBuilder.Entity<StockLot>().HasIndex(stockLot => new
            {
                stockLot.ExpiryDate,
                stockLot.RemainingQuantity
            });

            modelBuilder.Entity<PosProductCatalogEntry>()
                .HasIndex(entry => new { entry.ProductId, entry.ProductUnitId })
                .IsUnique();
            modelBuilder.Entity<PosProductCatalogEntry>()
                .HasIndex(entry => entry.AlternateBarcode);
            modelBuilder.Entity<PosProductCatalogEntry>()
                .HasIndex(entry => entry.ProductName);
            modelBuilder.Entity<PosProductCatalogEntry>()
                .HasIndex(entry => entry.AvailableToSale);

            modelBuilder.Entity<ProductUnit>()
                .HasOne(pu => pu.Unit)
                .WithMany()
                .HasForeignKey(pu => pu.UnitId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<SubCategoryBrand>()
                .HasOne(sb => sb.SubCategory)
                .WithMany(s => s.SubCategoryBrands)
                .HasForeignKey(sb => sb.SubCategoryId);

            modelBuilder.Entity<SubCategoryBrand>()
                .HasOne(sb => sb.Brand)
                .WithMany(b => b.SubCategoryBrands)
                .HasForeignKey(sb => sb.BrandId);

            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                if (typeof(ISoftDelete).IsAssignableFrom(entityType.ClrType))
                {
                    modelBuilder.Entity(entityType.ClrType)
                        .HasQueryFilter(GetIsDeletedRestriction(entityType.ClrType));
                }
            }
        }

        private static LambdaExpression GetIsDeletedRestriction(Type type)
        {
            var param = Expression.Parameter(type, "e");
            var prop = Expression.Property(param, nameof(ISoftDelete.IsDeleted));
            var condition = Expression.Equal(prop, Expression.Constant(false));
            return Expression.Lambda(condition, param);
        }
    }
}
