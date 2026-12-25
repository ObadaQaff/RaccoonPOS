using AutoMapper;
using System.Net.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PdfSharpCore.Fonts;
using PdfSharpCore.Utils;
using QuestPDF.Infrastructure;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Application.Service.Audit;
using RaccoonWarehouse.Application.Service.AuthService;
using RaccoonWarehouse.Application.Service.Brands;
using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.CustomerRequests;
using RaccoonWarehouse.Application.Service.Categories;
using RaccoonWarehouse.Application.Service.Checks;
using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.InvoiceLines;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.ProductUnits;
using RaccoonWarehouse.Application.Service.PurchaseOrders;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.StockDocuments;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.StockTransactions;
using RaccoonWarehouse.Application.Service.SubCategories;
using RaccoonWarehouse.Application.Service.Units;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.Vouchers;
using RaccoonWarehouse.Application.Service.Warehouses;
using RaccoonWarehouse.Application.Service.Notifications;
using RaccoonWarehouse.Application.Service.Orders;
using RaccoonWarehouse.Auth;
using RaccoonWarehouse.Integration;
using RaccoonWarehouse.Accounting;
using RaccoonWarehouse.Accounting.Services;
using RaccoonWarehouse.Accounting.ViewModels;
using RaccoonWarehouse.Brands;
using RaccoonWarehouse.Categories;
using RaccoonWarehouse.CustomerRequests;
using RaccoonWarehouse.LostCustomers;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Data.Repository;
using RaccoonWarehouse.Delegates;
using RaccoonWarehouse.Employees;
using RaccoonWarehouse.Permissions;
using RaccoonWarehouse.Domain.InvoiceLines;
using RaccoonWarehouse.FinancialTransactions;
using RaccoonWarehouse.FinancialTransactions.Reports;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Invoices;
using RaccoonWarehouse.Insurance;
using RaccoonWarehouse.Invoices.Reports;
using RaccoonWarehouse.Licensing;
using RaccoonWarehouse.Modules.Reports;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Navigation.Modules;
using RaccoonWarehouse.Orders;
using RaccoonWarehouse.Products;
using RaccoonWarehouse.PurchaseOrders;
using RaccoonWarehouse.Products.Reports;
using RaccoonWarehouse.POS;
using RaccoonWarehouse.Reports;
using RaccoonWarehouse.Stocks;
using RaccoonWarehouse.Stocks.Reports;
using RaccoonWarehouse.SubCategories;
using RaccoonWarehouse.Settings;
using RaccoonWarehouse.Units;
using RaccoonWarehouse.Vouchers;
using RaccoonWarehouse.Warehouses;
using RaccoonWarehouse.Notifications;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;               
using System.Windows.Controls;
using System.Windows.Threading;

namespace RaccoonWarehouse
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        public IServiceProvider ServiceProvider { get; private set; }
        public AppLanguage CurrentLanguage { get; private set; } = AppLanguage.Arabic;
        private static readonly DependencyProperty IsWindowLocalizedProperty =
            DependencyProperty.RegisterAttached(
                "IsWindowLocalized",
                typeof(bool),
                typeof(App),
                new PropertyMetadata(false));
        private static readonly DependencyProperty IsWindowLocalizationScheduledProperty =
            DependencyProperty.RegisterAttached(
                "IsWindowLocalizationScheduled",
                typeof(bool),
                typeof(App),
                new PropertyMetadata(false));

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            AppDomain.CurrentDomain.FirstChanceException += CurrentDomain_FirstChanceException;
            CleanupOldExceptionLogs();
            DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
            QuestPDF.Settings.License = LicenseType.Community;
            RegisterLocalizationHooks();

            var services = new ServiceCollection();
            ConfigureServices(services);
            ServiceProvider = services.BuildServiceProvider();
            var notificationService = ServiceProvider.GetRequiredService<INotificationService>();
            notificationService.NotificationRaised += NotificationService_NotificationRaised;
            WriteRuntimeInfo();

            var loading = ScopedWindowFactory.Create<LoadingWindow>();

            // ✅ مهم جدًا
            MainWindow = loading;
            loading.Show();

            await Task.Delay(100); // allow render
            await InitializeLocalizationAsync();

            try
            {
                await InitializeLoginPrerequisitesAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"The application could not connect to the database or prepare login.\n{ex.Message}",
                    "Startup Error");
                Shutdown();
                return;
            }

            // 🔐 Login
            var login = ScopedWindowFactory.Create<LoginWindow>();
            ApplyRuntimeTitle(login);
            login.Owner = loading; // keeps login above the startup window and reachable from its taskbar button
            var loginResult = login.ShowDialog();

            if (loginResult == true)
            {
                try
                {
                    // Panda synchronization starts after database initialization.
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        UiText.T(
                            $"تعذر بدء مزامنة طلبات Panda: {ex.Message}",
                            $"Panda order synchronization could not start: {ex.Message}"),
                        UiText.T("خطأ مزامنة Panda", "Panda Synchronization Error"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                // Complete database/schema initialization before exposing the
                // dashboard. This prevents invoice searches from competing with
                // startup metadata/DDL checks on the hosted database.
                await InitializeAfterLoginAsync();

                var dashboard = ScopedWindowFactory.Create<Dashboard>();
                ApplyRuntimeTitle(dashboard);

                // ✅ غيّر MainWindow قبل الإغلاق
                MainWindow = dashboard;

                loading.Close();   // الآن آمن
                dashboard.Show();
            }
            else
            {
                Shutdown();
            }
        }

        private async Task StartPandaOrderSyncAsync()
        {
            try
            {
                await ServiceProvider.GetRequiredService<IPandaOrderSyncService>().StartAsync();
            }
            catch (Exception ex)
            {
                try
                {
                    var logDirectory = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "RaccoonWarehouse");
                    Directory.CreateDirectory(logDirectory);
                    File.AppendAllText(
                        Path.Combine(logDirectory, "startup.log"),
                        $"{DateTime.Now:O} Panda synchronization failed: {ex}\n",
                        Encoding.UTF8);
                }
                catch
                {
                    // Startup diagnostics must not interrupt the dashboard.
                }
            }
        }

        private void RegisterLocalizationHooks()
        {
            EventManager.RegisterClassHandler(
                typeof(Window),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler(LocalizeWindowOnLoaded),
                handledEventsToo: true);
        }

        private void LocalizeWindowOnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not Window window || ReferenceEquals(window, e.OriginalSource) is false)
                return;

            UiText.ApplyWindow(window);
            window.SetValue(IsWindowLocalizedProperty, true);
            ScheduleDeferredLocalization(window);
        }

        private void ScheduleDeferredLocalization(Window window)
        {
            if (window.GetValue(IsWindowLocalizationScheduledProperty) is true)
                return;

            window.SetValue(IsWindowLocalizationScheduledProperty, true);

            _ = window.Dispatcher.BeginInvoke(async () =>
            {
                var delays = new[] { 0, 150, 500, 1200 };

                foreach (var delay in delays)
                {
                    if (delay > 0)
                        await Task.Delay(delay);

                    if (!window.IsLoaded)
                        break;

                    UiText.ApplyWindow(window);
                    UiText.ApplyTranslations(window);
                }

                window.SetValue(IsWindowLocalizationScheduledProperty, false);
            }, DispatcherPriority.Background);
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (e.Exception is UnauthorizedAccessException || e.Exception.InnerException is UnauthorizedAccessException)
            {
                LogUnhandledException("DispatcherUnhandledException (access denied)", e.Exception);
                MessageBox.Show(UiText.T("تم رفض الوصول.", "Access was denied."), UiText.T("رفض الوصول", "Access Denied"));
                e.Handled = true;
                return;
            }
            LogUnhandledException("DispatcherUnhandledException", e.Exception);
            MessageBox.Show("حدث خطأ غير متوقع وتم تسجيله. الرجاء إعادة المحاولة أو التواصل مع الدعم إذا تكرر الخطأ.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            LogUnhandledException("AppDomainUnhandledException", e.ExceptionObject as Exception);
        }

        private void NotificationService_NotificationRaised(object? sender, RaccoonWarehouse.Domain.Notifications.AppNotificationDto notification)
        {
            Dispatcher.Invoke(() =>
            {
                var toast = ScopedWindowFactory.Create<NotificationToastWindow>();
                toast.ShowNotification(LocalizeNotification(notification));
            });
        }

        private static RaccoonWarehouse.Domain.Notifications.AppNotificationDto LocalizeNotification(
            RaccoonWarehouse.Domain.Notifications.AppNotificationDto notification)
        {
            if (!string.Equals(notification.Category, "OrderReceived", StringComparison.OrdinalIgnoreCase))
                return notification;

            return new RaccoonWarehouse.Domain.Notifications.AppNotificationDto
            {
                Title = UiText.T("استلام طلب جديد", "New order received"),
                Message = string.IsNullOrWhiteSpace(notification.Message)
                    ? UiText.T("تم استلام طلب جديد.", "A new order was received.")
                    : string.Format(
                        UiText.T("تم استلام الطلب رقم {0}.", "Order {0} was received."),
                        notification.Message),
                Category = notification.Category,
                Severity = notification.Severity,
                RecipientUserId = notification.RecipientUserId,
                RecipientRole = notification.RecipientRole,
                CreatedAt = notification.CreatedAt
            };
        }

        private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            LogUnhandledException("TaskSchedulerUnobservedTaskException", e.Exception);
            e.SetObserved();
        }

        // Logs every exception at the moment it is thrown, including ones that are later
        // caught, shown in a MessageBox, converted to Result.Fail, or silently swallowed.
        [ThreadStatic] private static bool _isLoggingFirstChance;
        private static readonly object FirstChanceLogSync = new();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Exception, object> LoggedFirstChanceExceptions = new();
        private const long MaxDailyExceptionLogBytes = 20 * 1024 * 1024;

        private static string ExceptionLogDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaccoonWarehouse",
            "Logs");

        private static void CurrentDomain_FirstChanceException(
            object? sender,
            System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
        {
            // Re-entrancy guard: a failure while logging must not log itself forever.
            if (_isLoggingFirstChance)
                return;

            var exception = e.Exception;
            // Cancellations are normal control flow (search debounce, closed windows).
            if (exception is OperationCanceledException)
                return;

            _isLoggingFirstChance = true;
            try
            {
                // The same exception is re-raised at every await on its way up: log it once.
                if (LoggedFirstChanceExceptions.TryGetValue(exception, out _))
                    return;
                LoggedFirstChanceExceptions.Add(exception, FirstChanceLogSync);

                var entry = new StringBuilder()
                    .AppendLine("========================================")
                    .AppendLine($"Date: {DateTime.Now:yyyy-MM-dd hh:mm:ss tt}")
                    .AppendLine($"Type: {exception.GetType().FullName}")
                    .AppendLine($"Message: {exception.Message}")
                    .AppendLine(exception.InnerException == null
                        ? "Inner: -"
                        : $"Inner: {exception.InnerException.GetType().FullName}: {exception.InnerException.Message}")
                    .AppendLine("Thrown at:")
                    .AppendLine(new StackTrace(1, true).ToString())
                    .ToString();

                lock (FirstChanceLogSync)
                {
                    Directory.CreateDirectory(ExceptionLogDirectory);
                    var logPath = Path.Combine(ExceptionLogDirectory, $"exceptions-{DateTime.Now:yyyy-MM-dd}.log");
                    var logFile = new FileInfo(logPath);
                    if (!logFile.Exists || logFile.Length < MaxDailyExceptionLogBytes)
                        File.AppendAllText(logPath, entry, Encoding.UTF8);
                }
            }
            catch
            {
                // Diagnostics must never interrupt the original operation.
            }
            finally
            {
                _isLoggingFirstChance = false;
            }
        }

        private static void CleanupOldExceptionLogs()
        {
            try
            {
                if (!Directory.Exists(ExceptionLogDirectory))
                    return;

                var cutoff = DateTime.Now.AddDays(-14);
                foreach (var pattern in new[] { "exceptions-*.log", "messages-*.log", "rejections-*.log" })
                {
                    foreach (var file in Directory.GetFiles(ExceptionLogDirectory, pattern))
                    {
                        if (File.GetLastWriteTime(file) < cutoff)
                            File.Delete(file);
                    }
                }
            }
            catch
            {
                // Old logs are cleaned up on a best-effort basis.
            }
        }

        private static void LogUnhandledException(string source, Exception? exception)
        {
            try
            {
                var logDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RaccoonWarehouse");
                Directory.CreateDirectory(logDirectory);

                var logPath = Path.Combine(logDirectory, "crash.log");
                var builder = new StringBuilder()
                    .AppendLine("========================================")
                    .AppendLine($"Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}")
                    .AppendLine($"Source: {source}")
                    .AppendLine(exception?.ToString() ?? "No exception details.");

                File.AppendAllText(logPath, builder.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Avoid secondary failures while reporting a crash.
            }
        }

        private static void WriteRuntimeInfo()
        {
            try
            {
                var logDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RaccoonWarehouse");
                Directory.CreateDirectory(logDirectory);

                var executablePath = Environment.ProcessPath ?? Assembly.GetExecutingAssembly().Location;
                var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
                var buildTime = File.Exists(executablePath)
                    ? File.GetLastWriteTime(executablePath).ToString("yyyy-MM-dd HH:mm:ss")
                    : "unknown";

                var content = new StringBuilder()
                    .AppendLine($"StartedAt={DateTime.Now:yyyy-MM-dd HH:mm:ss}")
                    .AppendLine($"ExecutablePath={executablePath}")
                    .AppendLine($"AssemblyVersion={version}")
                    .AppendLine($"BuildTime={buildTime}")
                    .ToString();

                File.WriteAllText(Path.Combine(logDirectory, "runtime-info.log"), content, Encoding.UTF8);
            }
            catch
            {
                // Avoid startup failure while writing diagnostics.
            }
        }

        private static void ApplyRuntimeTitle(Window window)
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
            var executablePath = Environment.ProcessPath ?? Assembly.GetExecutingAssembly().Location;
            var buildTime = File.Exists(executablePath)
                ? File.GetLastWriteTime(executablePath).ToString("yyyy-MM-dd HH:mm")
                : "unknown";

            window.Title = $"{window.Title} | build {version} | {buildTime}";
        }

        // ----------------------------------
        // 🔹 BACKGROUND WARMUP (DB, EF, DI)
        // ----------------------------------
        private async Task InitializeLoginPrerequisitesAsync()
        {
            using var scope = ServiceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.SetCommandTimeout(20);

            await db.Database.CanConnectAsync();
            await EnsureAppSettingsTableAsync(db);
            // Module flags (HR/Employees) must be known before the first login,
            // otherwise login attendance is skipped silently on a fresh start.
            await ServiceProvider.GetRequiredService<IModuleStateStore>().LoadAsync();
        }

        private async Task InitializeAfterLoginAsync()
        {
            try
            {
                await InitializeApplicationAsync();
                ServiceProvider.GetRequiredService<AccountingOperationProcessor>().Start();
                ServiceProvider.GetRequiredService<DelegateAutoProcessor>().Start();

                await ServiceProvider.GetRequiredService<IPandaOrderSyncService>().StartAsync();
            }
            catch (Exception ex)
            {
                try
                {
                    var logDirectory = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "RaccoonWarehouse");
                    Directory.CreateDirectory(logDirectory);
                    File.AppendAllText( 
                        Path.Combine(logDirectory, "startup.log"),
                        $"{DateTime.Now:O} Post-login initialization failed: {ex}\n",
                        Encoding.UTF8);
                }
                catch
                {
                    // Startup diagnostics must not interrupt the dashboard.
                }
            }
        }

        private async Task InitializeApplicationAsync()
        {
            await Task.Run(async () =>
            {
                using var scope = ServiceProvider.CreateScope();

                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Database.SetCommandTimeout(120);
                await db.Database.CanConnectAsync();
                await EnsureAppSettingsTableAsync(db);
                await scope.ServiceProvider.GetRequiredService<IModuleStateStore>().LoadAsync();
                await EnsureCheckSchemaAsync(db);
                await EnsureWarehouseSchemaAsync(db);
                await EnsureAccountingOperationsSchemaAsync(db);
                await CurrencySeeder.SeedBaseCurrencyAsync(db);
                await scope.ServiceProvider.GetRequiredService<IWarehouseService>().EnsureDefaultWarehousesAsync();
                try
                {
                    await scope.ServiceProvider.GetRequiredService<IWarehouseProfileService>()
                        .LoadAsync(RaccoonWarehouse.Settings.DeviceWarehousePreference.Get());
                }
                catch (Exception ex)
                {
                    // One warehouse and no warehouse on new documents is the safe default; the dashboard must still open.
                    System.Diagnostics.Trace.TraceWarning($"Warehouse profile was not loaded: {ex.Message}");
                }
                await scope.ServiceProvider.GetRequiredService<ILanguageSettingsService>().EnsureDefaultsAsync();
                await scope.ServiceProvider.GetRequiredService<IDelegateFeatureService>().EnsureDefaultsAsync();
                await scope.ServiceProvider.GetRequiredService<IAccountingFeatureService>().EnsureDefaultsAsync();
                await scope.ServiceProvider.GetRequiredService<IAccountingService>().EnsureDefaultAccountsAsync();
                await FiscalYearSeeder.SeedLegacyAsync(db);
                await AccountTreeSeeder.SeedAsync(db);
                await scope.ServiceProvider.GetRequiredService<IRecurringJournalService>().ExecuteDueAsync(DateTime.Today);

                // Force EF model & query compilation
                await db.Database.ExecuteSqlRawAsync("SELECT 1");

                // Warm AutoMapper
                var mapper = scope.ServiceProvider.GetRequiredService<IMapper>();
                mapper.Map<object>(new object());
            });
        }

        private static async Task EnsureAppSettingsTableAsync(ApplicationDbContext db)
        {
            const string sql = @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AppSettings]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [Key] NVARCHAR(150) NOT NULL,
        [Value] NVARCHAR(MAX) NULL,
        [Description] NVARCHAR(500) NULL,
        [CreatedDate] DATETIME2 NOT NULL,
        [UpdatedDate] DATETIME2 NOT NULL
    );
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_AppSettings_Key'
      AND object_id = OBJECT_ID(N'dbo.AppSettings')
)
BEGIN
    CREATE UNIQUE INDEX [IX_AppSettings_Key]
        ON [dbo].[AppSettings] ([Key]);
END;";

            await db.Database.ExecuteSqlRawAsync(sql);
        }

        private static async Task EnsureDelegateSchemaAsync(ApplicationDbContext db)
        {
            const string sql = @"
IF OBJECT_ID(N'dbo.[Delegate]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Delegate]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [UserId] INT NULL,
        [Code] NVARCHAR(50) NOT NULL,
        [FullName] NVARCHAR(200) NOT NULL,
        [PhoneNumber] NVARCHAR(50) NULL,
        [AlternatePhoneNumber] NVARCHAR(50) NULL,
        [Status] INT NOT NULL DEFAULT(1),
        [DelegateType] INT NOT NULL DEFAULT(5),
        [RegionId] INT NULL,
        [AreaName] NVARCHAR(200) NULL,
        [HireDate] DATETIME2 NULL,
        [Notes] NVARCHAR(1000) NULL,
        [CreatedBy] INT NULL,
        [ModifiedBy] INT NULL,
        [IsDeleted] BIT NOT NULL DEFAULT(0),
        [CreatedDate] DATETIME2 NOT NULL,
        [UpdatedDate] DATETIME2 NOT NULL
    );
END;

IF COL_LENGTH('Delegate', 'AreaName') IS NULL
BEGIN
    ALTER TABLE [dbo].[Delegate] ADD [AreaName] NVARCHAR(200) NULL;
END;

IF COL_LENGTH('Invoice', 'DelegateId') IS NULL
BEGIN
    ALTER TABLE [dbo].[Invoice] ADD [DelegateId] INT NULL;
END;

IF COL_LENGTH('User', 'CreditLimit') IS NULL
BEGIN
    ALTER TABLE [dbo].[User] ADD [CreditLimit] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_User_CreditLimit] DEFAULT (0);
END;

IF COL_LENGTH('User', 'CreditDays') IS NULL
BEGIN
    ALTER TABLE [dbo].[User] ADD [CreditDays] INT NOT NULL CONSTRAINT [DF_User_CreditDays] DEFAULT (0);
END;

IF COL_LENGTH('User', 'OpeningBalance') IS NULL
BEGIN
    ALTER TABLE [dbo].[User] ADD [OpeningBalance] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_User_OpeningBalance] DEFAULT (0);
END;

IF COL_LENGTH('User', 'CurrentBalance') IS NULL
BEGIN
    ALTER TABLE [dbo].[User] ADD [CurrentBalance] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_User_CurrentBalance] DEFAULT (0);
END;

IF COL_LENGTH('User', 'LastPaymentDate') IS NULL
BEGIN
    ALTER TABLE [dbo].[User] ADD [LastPaymentDate] DATETIME2 NULL;
END;

IF COL_LENGTH('User', 'CreditStatus') IS NULL
BEGIN
    ALTER TABLE [dbo].[User] ADD [CreditStatus] INT NOT NULL CONSTRAINT [DF_User_CreditStatus] DEFAULT (1);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Delegate_Code'
      AND object_id = OBJECT_ID(N'dbo.[Delegate]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_Delegate_Code] ON [dbo].[Delegate]([Code]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Delegate_UserId'
      AND object_id = OBJECT_ID(N'dbo.[Delegate]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_Delegate_UserId]
        ON [dbo].[Delegate]([UserId])
        WHERE [UserId] IS NOT NULL;
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Invoice_DelegateId'
      AND object_id = OBJECT_ID(N'dbo.[Invoice]')
)
BEGIN
    CREATE INDEX [IX_Invoice_DelegateId] ON [dbo].[Invoice]([DelegateId]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Delegate_User_UserId'
)
BEGIN
    ALTER TABLE [dbo].[Delegate]
        ADD CONSTRAINT [FK_Delegate_User_UserId]
        FOREIGN KEY ([UserId]) REFERENCES [dbo].[User]([Id]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Invoice_Delegate_DelegateId'
)
BEGIN
    ALTER TABLE [dbo].[Invoice]
        ADD CONSTRAINT [FK_Invoice_Delegate_DelegateId]
        FOREIGN KEY ([DelegateId]) REFERENCES [dbo].[Delegate]([Id]);
END;";

            await db.Database.ExecuteSqlRawAsync(sql);
        }

        private static async Task EnsureEmployeeSchemaAsync(ApplicationDbContext db)
        {
            const string sql = @"
IF OBJECT_ID(N'dbo.Employee', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Employee]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [UserId] INT NULL,
        [Code] NVARCHAR(50) NOT NULL,
        [FullName] NVARCHAR(200) NOT NULL,
        [PhoneNumber] NVARCHAR(50) NULL,
        [AlternatePhoneNumber] NVARCHAR(50) NULL,
        [Email] NVARCHAR(200) NULL,
        [NationalId] NVARCHAR(100) NULL,
        [HireDate] DATETIME2 NULL,
        [TerminationDate] DATETIME2 NULL,
        [Status] INT NOT NULL DEFAULT(1),
        [Gender] INT NULL,
        [JobTitle] NVARCHAR(150) NULL,
        [DepartmentId] INT NULL,
        [BranchId] INT NULL,
        [ManagerId] INT NULL,
        [BasicSalary] DECIMAL(18,2) NULL,
        [Notes] NVARCHAR(1000) NULL,
        [Address] NVARCHAR(500) NULL,
        [DateOfBirth] DATETIME2 NULL,
        [CreatedBy] INT NULL,
        [ModifiedBy] INT NULL,
        [IsDeleted] BIT NOT NULL DEFAULT(0),
        [CreatedDate] DATETIME2 NOT NULL,
        [UpdatedDate] DATETIME2 NOT NULL
    );
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Employee_Code'
      AND object_id = OBJECT_ID(N'dbo.Employee')
)
BEGIN
    CREATE UNIQUE INDEX [IX_Employee_Code] ON [dbo].[Employee]([Code]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Employee_UserId'
      AND object_id = OBJECT_ID(N'dbo.Employee')
)
BEGIN
    CREATE UNIQUE INDEX [IX_Employee_UserId]
        ON [dbo].[Employee]([UserId])
        WHERE [UserId] IS NOT NULL;
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Employee_BranchId'
      AND object_id = OBJECT_ID(N'dbo.Employee')
)
BEGIN
    CREATE INDEX [IX_Employee_BranchId] ON [dbo].[Employee]([BranchId]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Employee_DepartmentId'
      AND object_id = OBJECT_ID(N'dbo.Employee')
)
BEGIN
    CREATE INDEX [IX_Employee_DepartmentId] ON [dbo].[Employee]([DepartmentId]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Employee_Status'
      AND object_id = OBJECT_ID(N'dbo.Employee')
)
BEGIN
    CREATE INDEX [IX_Employee_Status] ON [dbo].[Employee]([Status]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Employee_User_UserId'
)
BEGIN
    ALTER TABLE [dbo].[Employee]
        ADD CONSTRAINT [FK_Employee_User_UserId]
        FOREIGN KEY ([UserId]) REFERENCES [dbo].[User]([Id]);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Employee_Employee_ManagerId'
)
BEGIN
    ALTER TABLE [dbo].[Employee]
        ADD CONSTRAINT [FK_Employee_Employee_ManagerId]
        FOREIGN KEY ([ManagerId]) REFERENCES [dbo].[Employee]([Id]);
END;";

            await db.Database.ExecuteSqlRawAsync(sql);
        }

        private static async Task EnsureAccountingOperationsSchemaAsync(ApplicationDbContext db)
        {
            const string sql = @"
IF OBJECT_ID(N'dbo.AccountingOperations', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AccountingOperations]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [ReferenceType] NVARCHAR(50) NOT NULL,
        [ReferenceId] INT NOT NULL,
        [ReferenceNumber] NVARCHAR(100) NOT NULL,
        [OperationType] NVARCHAR(100) NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL,
        [Status] INT NOT NULL,
        [RetryCount] INT NOT NULL,
        [LastError] NVARCHAR(4000) NULL,
        [LastAttemptDate] DATETIME2 NULL,
        [CompletedDate] DATETIME2 NULL,
        [NextAttemptDate] DATETIME2 NULL,
        [CreatedDate] DATETIME2 NOT NULL,
        [UpdatedDate] DATETIME2 NOT NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_AccountingOperations_Reference' AND object_id = OBJECT_ID(N'dbo.AccountingOperations'))
BEGIN
    CREATE UNIQUE INDEX [UX_AccountingOperations_Reference]
        ON [dbo].[AccountingOperations] ([ReferenceType], [ReferenceId], [OperationType]);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AccountingOperations_Status_NextAttempt' AND object_id = OBJECT_ID(N'dbo.AccountingOperations'))
BEGIN
    CREATE INDEX [IX_AccountingOperations_Status_NextAttempt]
        ON [dbo].[AccountingOperations] ([Status], [NextAttemptDate]);
END;";

            await db.Database.ExecuteSqlRawAsync(sql);
        }

        private static async Task EnsureWarehouseSchemaAsync(ApplicationDbContext db)
        {
            const string sql = @"
IF OBJECT_ID(N'dbo.Warehouse', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.Warehouse', N'CostCenterId') IS NULL
BEGIN
    ALTER TABLE [dbo].[Warehouse] ADD [CostCenterId] INT NULL;
END;";

            await db.Database.ExecuteSqlRawAsync(sql);
        }

        private static async Task EnsureCheckSchemaAsync(ApplicationDbContext db)
        {
            const string sql = @"
IF OBJECT_ID(N'dbo.[Check]', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.[Check]', N'Status') IS NULL
BEGIN
    ALTER TABLE [dbo].[Check] ADD [Status] INT NOT NULL CONSTRAINT [DF_Check_Status] DEFAULT (1);
END;

IF OBJECT_ID(N'dbo.[Checks]', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.[Checks]', N'Status') IS NULL
BEGIN
    ALTER TABLE [dbo].[Checks] ADD [Status] INT NOT NULL CONSTRAINT [DF_Checks_Status] DEFAULT (1);
END;

IF OBJECT_ID(N'dbo.[Check]', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.[Check]', N'OpeningDirection') IS NULL
BEGIN
    ALTER TABLE [dbo].[Check] ADD [OpeningDirection] INT NULL;
END;

IF OBJECT_ID(N'dbo.[Check]', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.[Check]', N'OpeningPartyUserId') IS NULL
BEGIN
    ALTER TABLE [dbo].[Check] ADD [OpeningPartyUserId] INT NULL;
END;";

            await db.Database.ExecuteSqlRawAsync(sql);
        }

        private async Task InitializeLocalizationAsync()
        {
            try
            {
                using var scope = ServiceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Database.SetCommandTimeout(10);
                await EnsureAppSettingsTableAsync(db);

                var languageService = scope.ServiceProvider.GetRequiredService<ILanguageSettingsService>();
                await languageService.EnsureDefaultsAsync();
                var language = await languageService.GetCurrentLanguageAsync();
                ApplyLanguage(language);
                try
                {
                    await scope.ServiceProvider.GetRequiredService<IBusinessProfileService>().LoadAsync();
                    UiText.ResetCache();
                }
                catch
                {
                    // The business profile keeps its default (Pharmacy) when it cannot be read.
                }
            }
            catch
            {
                ApplyLanguage(AppLanguage.Arabic);
            }
        }

        public void ApplyLanguage(AppLanguage language)
        {
            CurrentLanguage = language;

            var culture = language == AppLanguage.English
                ? new CultureInfo("en-US")
                : new CultureInfo("ar-JO");

            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;

            UiText.ResetCache();

            Resources["CurrentFlowDirection"] = language == AppLanguage.English
                ? FlowDirection.LeftToRight
                : FlowDirection.RightToLeft;

            Resources["CurrentTextAlignment"] = language == AppLanguage.English
                ? TextAlignment.Left
                : TextAlignment.Right;
        }

        public bool IsEnglish => CurrentLanguage == AppLanguage.English;

        public void Restart()
        {
            var executablePath = Environment.ProcessPath ?? Assembly.GetExecutingAssembly().Location;
            Process.Start(new ProcessStartInfo
            {
                FileName = executablePath,
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            });

            Shutdown();
        }

        private void ConfigureServices(IServiceCollection services)
        {
            services.AddLogging();

            var windowMap = new Dictionary<string, Type>(StringComparer.Ordinal)
            {
                ["current-stock"] = typeof(CurrentStock),
                ["stock-movements"] = typeof(RaccoonWarehouse.Stocks.Reports.StockMovementsReport),
                ["sales-report"] = typeof(SalesReport),
                ["product-sales-average"] = typeof(ProductSalesAverageReport),
                ["purchase-report"] = typeof(PurchaseReportWindow),
                ["customer-requests-report"] = typeof(CustomerRequestsReportWindow),
                ["lost-customers-report"] = typeof(LostCustomersReportWindow),
                ["cashier-board"] = typeof(DailySalesReport),
                ["credit-sales"] = typeof(CreditSalesReport),
                ["inactive-products"] = typeof(InactiveProductsReport),
                ["discount-summary"] = typeof(DiscountSummaryReport),
                ["item-cost-detail"] = typeof(ItemCostDetailReport),
                ["price-list"] = typeof(PriceListReport),
                ["below-min-stock"] = typeof(LowStockReport),
                ["stock-balance-by-date"] = typeof(StockBalanceByDateReport),
                ["invoices-profit"] = typeof(InvoicesProfitBrowser),
                ["inventory-movement-summary"] = typeof(InventoryMovementSummary),
                ["stock-valuation"] = typeof(StockValuationReport),
                ["expiring-stock"] = typeof(ExpiringStockReport),
                ["product-profit"] = typeof(ProductProfitReport),
                ["cash-flow"] = typeof(CashFlowReport),
                ["invoice-payment-methods"] = typeof(InvoicePaymentMethodsReport),
                ["profit-loss"] = typeof(ProfitLossReport),
                ["stock-balances"] = typeof(StockBalancesReport),
                ["material-movements"] = typeof(MaterialMovementsReport),
                ["inactive-items"] = typeof(InactiveItemsReport),
                ["invoice-search"] = typeof(SearchSalesInvoiceWindow),
                ["vouchers-search"] = typeof(SearchVoucherWindow),
                ["pos"] = typeof(RaccoonWarehouse.Invoices.POS),
                ["orders"] = typeof(OrdersTable)
            };

            // Database
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(DatabaseConnectionStringProvider.GetConnectionString()));
            services.AddDbContextFactory<ApplicationDbContext>(options =>
                options.UseSqlServer(DatabaseConnectionStringProvider.GetConnectionString()));
            services.AddTransient<IUOW, UOW>();

            // AutoMapper
            services.AddAutoMapper(AppDomain.CurrentDomain.GetAssemblies());

            //session singelton 
            services.AddSingleton<IUserSession, UserSession>();
            services.AddScoped<RaccoonWarehouse.Core.Audit.IAuditLogService, AuditLogService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Audit.IAuditLogQueryService, RaccoonWarehouse.Application.Service.Audit.AuditLogQueryService>();
            services.AddSingleton<IReadOnlyDictionary<string, Type>>(windowMap);
            services.AddSingleton<IWindowNavigationService, WindowNavigationService>();
            services.AddSingleton<RaccoonWarehouse.Core.Localization.IUiTextLocalizer, UiTextLocalizer>();




            // UOW
            #region Services
            // Services
            services.AddScoped<IUserService, UserService>();
            services.AddSingleton<RaccoonWarehouse.Core.Permissions.IPermissionService, RaccoonWarehouse.Application.Service.Permissions.PermissionService>();
            services.AddSingleton<RaccoonWarehouse.Core.Permissions.IPermissionActionResolver, RaccoonWarehouse.Application.Service.Permissions.PermissionActionResolver>();
            services.AddScoped<RaccoonWarehouse.Core.Permissions.IPermissionManagementService, RaccoonWarehouse.Application.Service.Permissions.PermissionManagementService>();
            services.AddScoped<ICategoryService, CategoryService>();
            services.AddScoped<ISubCategoryService, SubCategoryService>();
            services.AddScoped<IPosProductCatalogService, PosProductCatalogService>();
            services.AddSingleton<IPosProductCatalogRefreshQueue, PosProductCatalogRefreshQueue>();
            services.AddScoped<IProductService, ProductService>();
            services.AddScoped<IBrandService, BrandService>();
            services.AddScoped<IProductUnitService, ProductUnitService>();
            services.AddScoped<IWarehouseService, WarehouseService>();
            services.AddScoped<IInvoiceLineService, InvoiceLineService>();
            services.AddScoped<IInvoiceService>(sp => new InvoiceService(
                sp.GetRequiredService<ApplicationDbContext>(),
                sp.GetRequiredService<IUOW>(),
                sp.GetRequiredService<IMapper>(),
                sp.GetRequiredService<IAccountingService>()));
            services.AddScoped<IJordanEInvoiceService>(sp => new JordanEInvoiceService(
                sp.GetRequiredService<ApplicationDbContext>(),
                sp.GetRequiredService<DocumentBrandingService>(),
                sp.GetRequiredService<IJordanEInvoiceSettingsService>(),
                new HttpClient()));
            services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();
            services.AddScoped<ICustomerRequestService, CustomerRequestService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.LostCustomers.ILostCustomerService, RaccoonWarehouse.Application.Service.LostCustomers.LostCustomerService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.PurchaseRequests.IPurchaseRequestService, RaccoonWarehouse.Application.Service.PurchaseRequests.PurchaseRequestService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.GoodsReceipts.IGoodsReceiptService, RaccoonWarehouse.Application.Service.GoodsReceipts.GoodsReceiptService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.PurchaseInvoiceMatches.IPurchaseInvoiceMatchService, RaccoonWarehouse.Application.Service.PurchaseInvoiceMatches.PurchaseInvoiceMatchService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.SupplierPayments.ISupplierPaymentAllocationService, RaccoonWarehouse.Application.Service.SupplierPayments.SupplierPaymentAllocationService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.PurchaseReturns.IPurchaseReturnService, RaccoonWarehouse.Application.Service.PurchaseReturns.PurchaseReturnService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.PurchaseControl.IPurchaseControlService, RaccoonWarehouse.Application.Service.PurchaseControl.PurchaseControlService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Insurance.IInsuranceManagementService, RaccoonWarehouse.Application.Service.Insurance.InsuranceManagementService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Insurance.PosInsuranceBillingService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Insurance.InsuranceReportService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Insurance.InsuranceReturnService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Insurance.InsuranceReceiptService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Purchases.PurchaseBonusReturnService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Insurance.IInsuranceCoverageService, RaccoonWarehouse.Application.Service.Insurance.InsuranceCoverageService>();
            services.AddSingleton<RaccoonWarehouse.Application.Service.Insurance.IInsuranceProvider, RaccoonWarehouse.Application.Service.Insurance.ManualInsuranceProvider>();
            services.AddScoped<ISaleCheckoutService, SaleCheckoutService>();
            // Temporary Box API integration. Remove this registration with the isolated service when retired.
            services.AddSingleton<IBoxCartApiService, BoxCartApiService>();
            services.AddScoped<IEndpointOrderStatusService, EndpointOrderStatusService>();
            services.AddScoped<IBoxOrderImportService, BoxOrderImportService>();
            services.AddScoped<IPandaOrderProcessor, PandaOrderProcessor>();
            services.AddSingleton<IPandaOrderSyncService, PandaOrderSyncService>();
            services.AddScoped<IUnitService, UnitService>();
            services.AddScoped<IVoucherService>(sp => new VoucherService(
                sp.GetRequiredService<ApplicationDbContext>(),
                sp.GetRequiredService<IUOW>(),
                sp.GetRequiredService<IMapper>(),
                sp.GetRequiredService<IAccountingService>(),
                sp.GetRequiredService<IPermissionService>()));
            services.AddScoped<IStockService>(sp => new StockService(
                sp.GetRequiredService<ApplicationDbContext>(),
                sp.GetRequiredService<IUOW>(),
                sp.GetRequiredService<IMapper>(),
                sp.GetRequiredService<IAccountingService>(),
                sp.GetRequiredService<IInventoryCostingSettingsService>(),
                sp.GetRequiredService<IPosProductCatalogService>(),
                sp.GetRequiredService<IPosProductCatalogRefreshQueue>(),
                sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>()));
            services.AddScoped<IStockTransactionService, StockTransactionService>();
            services.AddScoped<IStockDocumentService>(sp => new StockDocumentService(
                sp.GetRequiredService<ApplicationDbContext>(),
                sp.GetRequiredService<IUOW>(),
                sp.GetRequiredService<IMapper>(),
                sp.GetRequiredService<IAccountingService>()));
            services.AddScoped<IFalconStockImportService, FalconStockImportService>();
            services.AddScoped<IStockReportService, StockReportService>();
            services.AddScoped<ICheckService, CheckService>();
            services.AddSingleton<ICheckReminderService, CheckReminderService>();
            services.AddSingleton<RaccoonWarehouse.Application.Service.Announcements.IAnnouncementService, RaccoonWarehouse.Application.Service.Announcements.AnnouncementService>();
            services.AddSingleton<RaccoonWarehouse.Application.Service.Announcements.IAnnouncementMediaServer, RaccoonWarehouse.Application.Service.Announcements.AnnouncementMediaServer>();
            services.AddScoped<IFinancialTransactionService, FinancialTransactionService>();
            services.AddScoped<IAccountingService, AccountingService>();
            services.AddScoped<IAccountingPostingMappingService, AccountingPostingMappingService>();
            services.AddScoped<IAccountingOperationService, AccountingOperationService>();
            services.AddSingleton<AccountingOperationProcessor>();
            services.AddScoped<IAccountingFeatureService, AccountingFeatureService>();
            services.AddScoped<IAccountTreeService, AccountTreeService>();
            services.AddScoped<ICurrencyService, CurrencyService>();
            services.AddScoped<ITaxService, TaxService>();
            services.AddScoped<IAgingReportService, AgingReportService>();
            services.AddScoped<IVatReportService, VatReportService>();
            services.AddScoped<UserStatementService>();
            services.AddScoped<IUserStatementService>(provider => provider.GetRequiredService<UserStatementService>());
            services.AddScoped<IBankReconciliationService, BankReconciliationService>();
            services.AddScoped<IRecurringJournalService, RecurringJournalService>();
            services.AddScoped<IProfitAndLossService, ProfitAndLossService>();
            services.AddScoped<ICashFlowService, CashFlowService>();
            services.AddScoped<ITrialBalanceService, TrialBalanceService>();
            services.AddScoped<IGeneralLedgerService, GeneralLedgerService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Dashboard.DashboardService>();
            services.AddScoped<SourceDocumentNavigationService>();
            services.AddTransient<AccountTreeViewModel>();
            services.AddTransient<AddAccountViewModel>();
            services.AddSingleton<IDialogService, DialogService>();
            services.AddScoped<IFiscalYearService, FiscalYearService>();
            services.AddScoped<IOpeningBalanceService, OpeningBalanceService>();
            services.AddScoped<ICostCenterService, CostCenterService>();
            services.AddScoped<ICostCenterProfitService, CostCenterProfitService>();
            services.AddSingleton<IAccountService, AccountService>();
            services.AddScoped<ILanguageSettingsService, LanguageSettingsService>();
            services.AddScoped<IBusinessProfileService, BusinessProfileService>();
            services.AddScoped<IWarehouseProfileService, WarehouseProfileService>();
            services.AddScoped<IInventoryCostingSettingsService, InventoryCostingSettingsService>();
            services.AddScoped<IRefundAuthorizationCodeService, RefundAuthorizationCodeService>();
            services.AddScoped<IPosRowColorRuleService, PosRowColorRuleService>();
            services.AddScoped<IJordanEInvoiceSettingsService, JordanEInvoiceSettingsService>();
            services.AddScoped<IDelegateService, DelegateService>();
            services.AddScoped<IDelegateFeatureService, DelegateFeatureService>();
            services.AddScoped<IDelegateSetupService, DelegateSetupService>();
            services.AddScoped<IDelegateOperationsService, DelegateOperationsService>();
            services.AddScoped<IDelegatePerformanceService, DelegatePerformanceService>();
            services.AddScoped<IDelegateDemoDataService, DelegateDemoDataService>();
            services.AddSingleton<DelegateAutoProcessor>();
            services.AddScoped<IEmployeeService, EmployeeService>();
            services.AddScoped<RaccoonWarehouse.Core.GoalsTasks.IGoalsTasksService, RaccoonWarehouse.Application.Service.GoalsTasks.GoalsTasksService>();
            services.AddScoped<RaccoonWarehouse.Core.GoalsTasks.IWorkRoutineService, RaccoonWarehouse.Application.Service.GoalsTasks.GoalsTasksService>();
            services.AddTransient<RaccoonWarehouse.GoalsTasks.GoalsWindow>();
            services.AddTransient<RaccoonWarehouse.GoalsTasks.TasksWindow>();
            services.AddTransient<RaccoonWarehouse.GoalsTasks.GoalsTasksSettingsWindow>();
            services.AddSingleton<IModuleStateStore, ModuleStateStore>();
            services.AddSingleton<IModuleConfiguration>(sp => sp.GetRequiredService<IModuleStateStore>());
            services.AddScoped<IShiftService, ShiftService>();
            services.AddScoped<IHrService, HrService>();
            services.AddScoped<IAttendanceDayService, AttendanceDayService>();
            services.AddSingleton<ILoadingService, LoadingService>();
            services.AddScoped<ICashierSessionService, CashierSessionService>();
            services.AddScoped<ICashierSessionSettlementService, CashierSessionSettlementService>();
            services.AddScoped<IAuthService, AuthService>();
            services.AddSingleton<INotificationService, NotificationService>();
            services.AddSingleton<IUserNotificationService, UserNotificationService>();
            services.AddSingleton<IDocumentNotificationService, DocumentNotificationService>();
            services.AddAppModule(new ReportsAppModule());
            services.AddSingleton<RaccoonWarehouse.Application.Service.ChatAssistant.ChatAssistantLexicon>();
            services.AddScoped<RaccoonWarehouse.Application.Service.ChatAssistant.ChatAssistantPermissionGuard>();
            services.AddSingleton<RaccoonWarehouse.Core.ChatAssistant.IChatAssistantKnowledgeService, RaccoonWarehouse.Application.Service.ChatAssistant.ChatAssistantKnowledgeService>();
            services.AddScoped<RaccoonWarehouse.Core.ChatAssistant.IChatAssistantDataService, RaccoonWarehouse.Application.Service.ChatAssistant.ChatAssistantDataService>();
            services.AddScoped<RaccoonWarehouse.Core.ChatAssistant.IChatAssistantService, RaccoonWarehouse.Application.Service.ChatAssistant.LocalChatAssistantService>();
            services.AddTransient<IModuleDefinitionProvider, ProductsDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, CategoriesDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, SalesDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, PurchaseOrdersDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, WarehousesDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, BrandsDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, SettingsDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, UsersDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, DelegatesDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, EmployeesDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, GoalsTasksDashboardModule>();
            services.AddTransient<IDashboardActionHandler, GoalsTasksDashboardActionHandler>();
            services.AddTransient<IModuleDefinitionProvider, HrDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, CustomersDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, InsuranceDashboardModule>();
            services.AddTransient<IModuleDefinitionProvider, AccountingDashboardModule>();
            services.AddTransient<DashboardModuleRegistry>();
            services.AddTransient<IDashboardActionHandler, ProductsDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, LotsDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, CategoriesDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, SalesDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, WarehousesDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, BrandsDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, SettingsDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, UsersDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, EmployeesDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, HrDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, CustomersDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, InsuranceDashboardActionHandler>();
            services.AddTransient<IDashboardActionHandler, AccountingDashboardActionHandler>();
            services.AddTransient<DashboardActionRegistry>();

            #endregion

            #region Views
            // Views (Windows)
            services.AddTransient<Dashboard>();
            services.AddTransient<MyWorkPanel>();
            services.AddTransient<EmployeeWorkspacePanel>();
            services.AddScoped<IEmployeeWorkspaceService, EmployeeWorkspaceService>();
            services.AddTransient<AccountsTable>();
            services.AddTransient<AddAccountDialog>();
            services.AddTransient<CreateJournalEntry>();
            services.AddTransient<JournalEntriesBrowser>();
            services.AddTransient<AccountingOperationsBrowser>();
            services.AddTransient<FiscalYearsWindow>();
            services.AddTransient<TrialBalanceReport>();
            services.AddTransient<GeneralLedgerReport>();
            services.AddTransient<BalanceSheetReport>();
            services.AddTransient<UserStatementWindow>();
            services.AddTransient<IPartyBalanceReportService, PartyBalanceReportService>();
            services.AddTransient<PartyBalanceReport>();
            services.AddTransient<AgingReportWindow>();
            services.AddTransient<VatReportWindow>();
            services.AddTransient<CostCentersWindow>();
            services.AddTransient<CostCenterProfitReportWindow>();
            services.AddTransient<BankAccountsWindow>();
            services.AddTransient<BankReconciliationWindow>();
            services.AddTransient<OpeningBalancesWindow>();
            services.AddTransient<ChecksDashboard>();
            services.AddTransient<AccountingFeatureSettingsWindow>();


            services.AddTransient<UsersTable>();
            services.AddTransient<CustomersTable>();
            services.AddTransient<UpdateUser>();
            services.AddTransient<CreateUser>();
            services.AddTransient<DelegatesTable>();
            services.AddTransient<DelegateEditWindow>();
            services.AddTransient<SalesRegionsWindow>();
            services.AddTransient<DelegateProfilesWindow>();
            services.AddTransient<DelegateCustomersWindow>();
            services.AddTransient<DelegateOrdersWindow>();
            services.AddTransient<DelegateOrderDetailsWindow>();
            services.AddTransient<DelegateCashWindow>();
            services.AddTransient<DelegateReturnsWindow>();
            services.AddTransient<DelegateVanStockWindow>();
            services.AddTransient<DelegateBoardWindow>();
            services.AddTransient<DelegateVisitsReportWindow>();
            services.AddTransient<DelegateSalesReportWindow>();
            services.AddTransient<DelegatePerformanceWindow>();
            services.AddTransient<DelegateDetails>();
            services.AddTransient<DelegateFeatureSettingsWindow>();
            services.AddTransient<EmployeesTable>();
            services.AddTransient<EmployeeFeatureSettingsWindow>();
            services.AddTransient<EmployeeProfileWindow>();
            services.AddTransient<EmployeeUserSearchWindow>();
            services.AddTransient<ShiftManagementWindow>();
            services.AddTransient<HrDashboardWindow>();
            services.AddTransient<HrAttendanceWindow>();
            services.AddTransient<HrLeaveManagementWindow>();
            services.AddTransient<LeaveRequestWindow>();
            services.AddTransient<LeaveDetailsWindow>();
            services.AddTransient<LeaveTypesWindow>();
            services.AddTransient<HrReportsWindow>();
            services.AddTransient<HrPayrollWindow>();
            services.AddTransient<PayrollEditWindow>();
            services.AddTransient<HrFeatureSettingsWindow>();
            services.AddTransient<PermissionGroupsWindow>();

            services.AddTransient<CategoriesTable>();
            services.AddTransient<CreateCategory>();
            services.AddTransient<UpdateCategory>();
            services.AddTransient<SubCategoryTable>();
            services.AddTransient<CreateSubCategory>();
            services.AddTransient<UpdateSubCategory>();
            services.AddTransient<CreateStock>();
            services.AddTransient<CreateProduct>();
            services.AddTransient<CreateBrand>();
            services.AddTransient<UpdateBrand>();
            services.AddTransient<BrandsTable>();

            services.AddTransient<ProductsTable>();
            services.AddTransient<UpdateProduct>();
            services.AddTransient<LowStockReport>();
            services.AddTransient<StockBalanceByDateReport>();
            services.AddTransient<InventoryMovementSummary>();
            services.AddTransient<StockValuationReport>();
            services.AddTransient<ExpiringStockReport>();
            services.AddTransient<ProductProfitReport>();
            services.AddTransient<InactiveProductsReport>();

            services.AddTransient<CreateWarehouse>();
            services.AddTransient<WarehousesTable>();

            services.AddTransient<UnitsTable>();
            services.AddTransient<CreateUnit>();
            services.AddTransient<UpdateUnit>();
            services.AddTransient<CreateSalesInvoice>();
            services.AddTransient<SupplierJoFotaraReferenceWindow>();

            services.AddTransient<PayInvoice>();
            services.AddTransient<PurchaseReturnWindow>();
            services.AddTransient<PurchaseOrdersWindow>();
            services.AddTransient<RaccoonWarehouse.PurchaseOrders.PurchaseOrderEditWindow>();
            services.AddTransient<RaccoonWarehouse.PurchaseRequests.PurchaseRequestsWindow>();
            services.AddTransient<RaccoonWarehouse.PurchaseRequests.PurchaseRequestEditorWindow>();
            services.AddTransient<RaccoonWarehouse.PurchaseRequests.PurchaseRequestApprovalWindow>();
            services.AddTransient<RaccoonWarehouse.PurchaseRequests.PurchaseRequestDetailsWindow>();
            services.AddTransient<RaccoonWarehouse.PurchaseControl.PurchaseControlWindow>();
            services.AddTransient<RaccoonWarehouse.PurchaseControl.PurchaseControlDashboardWindow>();
            services.AddTransient<RaccoonWarehouse.GoodsReceipts.GoodsReceiptsWindow>();
            services.AddTransient<InsuranceCompaniesWindow>();
            services.AddTransient<CreateInsuranceCompany>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Settings.DocumentBrandingService>();
            services.AddScoped<DashboardAppearanceService>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Vouchers.VoucherPrintDataService>();
            services.AddTransient<RaccoonWarehouse.Settings.DocumentBrandingWindow>();
            services.AddTransient<RaccoonWarehouse.Settings.DashboardAppearanceWindow>();
            services.AddSingleton<RaccoonWarehouse.Helpers.Pdf.IReceiptQrProvider, RaccoonWarehouse.Helpers.Pdf.TestReceiptQrProvider>();
            services.AddTransient<InsuranceClaimsWindow>();
            services.AddTransient<InsuranceSettlementWindow>();
            services.AddTransient<InsuranceSetupWindow>();
            services.AddTransient<InsuranceReportWindow>();
            services.AddTransient<InsuranceInvoiceWindow>();

            services.AddTransient<CashFlowReport>();
            services.AddTransient<InvoicePaymentMethodsReport>();
            services.AddTransient<ProfitLossReport>();


            services.AddTransient<SalesReturn>();
            services.AddTransient<StockOut>();
            services.AddTransient<StockIn>();
            services.AddTransient<CurrentStock>();
            services.AddTransient<StockAdjustmentWindow>();
            services.AddTransient<StockLotsWindow>();
            services.AddTransient<ImportOrder>();
            services.AddTransient<OrdersTable>();
            services.AddTransient<OrderInvoiceDetails>();
            services.AddTransient<MaterialMovementsReport>();
            services.AddTransient<RaccoonWarehouse.Stocks.Reports.StockMovementsReport>();
            services.AddTransient<SalesReport>();
            services.AddTransient<ProductSalesAverageReport>();
            services.AddScoped<RaccoonWarehouse.Application.Service.Sales.ProductSalesAverageService>();
            services.AddTransient<PurchaseReportWindow>();
            services.AddTransient<CreditSalesReport>();
            services.AddTransient<InactiveItemsReport>();

            services.AddTransient<DiscountSummaryReport>();
            services.AddTransient<ItemCostDetailReport>();
            services.AddTransient<PriceListReport>();
            services.AddTransient<BelowMinimumStockReport>();

            services.AddTransient<StockBalancesReport>();
            services.AddTransient<PaymentVoucher>();
            services.AddTransient<CreateVoucher>();

            services.AddTransient<SearchStockInWindow>();
            services.AddTransient<SearchSalesInvoiceWindow>();
            services.AddTransient<SearchVoucherWindow>();
            services.AddTransient<InvoicesProfitBrowser>();
            services.AddTransient<InvoiceCostRepairPreview>();
            services.AddTransient<DailySalesReport>();
            services.AddTransient<ShiftSearchWindow>();
            services.AddTransient<Invoices.POS>();
            services.AddTransient<CustomerRequestCreateWindow>();
            services.AddTransient<CustomerRequestsWindow>();
            services.AddTransient<CustomerRequestReceivingWindow>();
            services.AddTransient<CustomerRequestsReportWindow>();
            services.AddTransient<CustomerRequestDetailsWindow>();
            services.AddTransient<LostCustomerCreateWindow>();
            services.AddTransient<LostCustomersWindow>();
            services.AddTransient<LostCustomersReportWindow>();

            //Loading Window
            services.AddTransient<LoadingWindow>();
            services.AddTransient<NotificationToastWindow>();
            services.AddTransient<RaccoonWarehouse.ChatAssistant.ChatAssistantWindow>();
            services.AddTransient<RaccoonWarehouse.ChatAssistant.ChatAssistantActionLauncher>();
            services.AddTransient<RaccoonWarehouse.ChatAssistant.ChatSuggestionProvider>();
            services.AddTransient<RaccoonWarehouse.ChatAssistant.ViewModels.ChatViewModel>();

            services.AddTransient<ReceiptWindow>();
            services.AddTransient<PaymentWindow>();
            //login window
            services.AddTransient<LoginWindow>();
            services.AddTransient<LicenseExpiredWindow>();
            services.AddTransient<StartCashierSessionWindow>();
            services.AddTransient<CloseCashierSessionWindow>();
            services.AddTransient<RaccoonWarehouse.Settings.AuditLogsWindow>();
            services.AddTransient<LanguageSettingsWindow>();
            services.AddTransient<BusinessProfileWindow>();
            services.AddTransient<WarehouseSettingsWindow>();
            services.AddTransient<NotificationSettingsWindow>();
            services.AddTransient<InventoryCostingSettingsWindow>();
            services.AddTransient<RefundCodeSettingsWindow>();
            services.AddTransient<JordanEInvoiceSettingsWindow>();
            services.AddTransient<PosRowColorSettingsWindow>();
            #endregion

        }




    }

}
