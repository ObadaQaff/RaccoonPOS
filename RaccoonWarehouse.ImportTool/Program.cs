using ClosedXML.Excel;
using AutoMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Helper;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Data.Repository;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Units;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Warehouses;
using System.Globalization;
using System.Net.Http;

namespace RaccoonWarehouse.ImportTool;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args is ["--dashboard-preview"] or ["--dashboard-post"])
            return await InvoiceImportWorkflow.RunAsync(args[0] == "--dashboard-post");

        var options = ImportOptions.Parse(args);
        if (options == null)
        {
            PrintUsage();
            return 2;
        }

        try
        {
            if (options.TemplatePath != null)
            {
                TemplateWriter.Write(options.TemplatePath);
                Console.WriteLine($"Template created: {Path.GetFullPath(options.TemplatePath)}");
                return 0;
            }
            var inputPath = await ResolveInputAsync(options.Input!);
            var outputPath = Path.GetFullPath(options.ReportPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

            var workbook = PurchaseWorkbookReader.Read(inputPath);
            if (options.Limit.HasValue)
                workbook = workbook.TakeInvoices(options.Limit.Value);
            var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlServer(options.ConnectionString)
                .Options;

            await using var db = new ApplicationDbContext(dbOptions);
            var validator = new PurchaseValidationService(db);
            var report = await validator.ValidateAsync(workbook, options.CreateMissing, options.Stage);
            if (options.Execute && options.Stage != PurchaseImportStage.All)
                throw new InvalidOperationException("Execution is allowed only with --stage all. Validate each stage first, then run the complete import.");
            if (!options.Execute || report.ErrorCount > 0)
            {
                await ValidationReportWriter.WriteAsync(outputPath, report);
                Console.WriteLine($"Validation completed. Invoices: {report.InvoiceCount}, lines: {report.LineCount}, errors: {report.ErrorCount}, warnings: {report.WarningCount}.");
                foreach (var group in report.Issues.Where(x => x.Severity == ValidationSeverity.Error).GroupBy(x => x.Field).OrderByDescending(x => x.Count()))
                    Console.WriteLine($"  {group.Key}: {group.Count()} errors");
                Console.WriteLine($"Detailed report: {outputPath}");
                return report.ErrorCount == 0 ? 0 : 1;
            }

            var execution = await ExecuteAsync(db, workbook, options);
            await ExecutionReportWriter.WriteAsync(outputPath, report, execution);

            Console.WriteLine($"Import completed. Invoices: {execution.Results.Count}, succeeded: {execution.SuccessCount}, failed: {execution.FailureCount}.");
            Console.WriteLine($"Detailed report: {outputPath}");
            return execution.FailureCount == 0 ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Validation failed: {exception.Message}");
            return 3;
        }
    }

    private static async Task<string> ResolveInputAsync(string input)
    {
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return Path.GetFullPath(input);

        var tempPath = Path.Combine(Path.GetTempPath(), $"roccopos-import-{Guid.NewGuid():N}.xlsx");
        using var client = new HttpClient();
        await using var source = await client.GetStreamAsync(uri);
        await using var target = File.Create(tempPath);
        await source.CopyToAsync(target);
        return tempPath;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("ROCCOPOS purchase validation");
        Console.WriteLine("Usage:");
        Console.WriteLine("  ROCCOPOS.ImportTool.exe --file <path-or-url> --connection <sql-connection-string> [--report <xlsx-path>]");
        Console.WriteLine("  ROCCOPOS.ImportTool.exe --file <path-or-url> --connection <sql-connection-string> --execute [--report <xlsx-path>]");
        Console.WriteLine("  Add --limit 5 to validate/import only the first five invoices in file order.");
        Console.WriteLine("  Add --create-missing --default-subcategory-id 1 --default-unit-id 1 to create missing master data.");
        Console.WriteLine("  Add --stage suppliers|units|products|invoices|posting|all to validate one stage.");
        Console.WriteLine("  ROCCOPOS.ImportTool.exe --template <xlsx-path>");
        Console.WriteLine("Sheets: PurchaseInvoices and PurchaseLines. This phase is read-only and does not write to the database.");
    }

    private static async Task<PurchaseExecutionReport> ExecuteAsync(
        ApplicationDbContext db,
        PurchaseWorkbook workbook,
        ImportOptions options)
    {
        var mapper = new MapperConfiguration(configuration => configuration.AddProfile<MappingProfile>()).CreateMapper();
        var uow = new UOW(db, mapper);
        var session = new UserSession();
        var currency = new CurrencyService(db);
        var accounting = new AccountingService(db, uow, mapper, currency);
        var invoiceService = new InvoiceService(db, uow, mapper, accounting);
        var stockService = new StockService(db, uow, mapper, accounting, new InventoryCostingSettingsService(db));
        using var permissionServices = new ServiceCollection().BuildServiceProvider();
        var scopeFactory = permissionServices.GetRequiredService<IServiceScopeFactory>();
        var permissions = new PermissionService(scopeFactory, new ModuleStateStore(scopeFactory));
        var financialService = new FinancialTransactionService(db, uow, mapper, session, accounting, permissions);
        var productService = new ProductService(db, uow, mapper);
        var workflow = new PurchaseImportWorkflow(db, uow, invoiceService, stockService, financialService, productService);
        return await workflow.ExecuteAsync(workbook, options.AllowSupplierUpdate, options.CreateMissing, options.DefaultSubCategoryId, options.DefaultUnitId);
    }
}

internal sealed record ImportOptions(string? Input, string? ConnectionString, string ReportPath, string? TemplatePath, bool Execute, bool AllowSupplierUpdate, int? Limit, bool CreateMissing, int DefaultSubCategoryId, int DefaultUnitId, PurchaseImportStage Stage)
{
    public static ImportOptions? Parse(string[] args)
    {
        string? input = null;
        string? connection = null;
        var report = Path.Combine(Environment.CurrentDirectory, "purchase-validation-report.xlsx");
        string? template = null;
        var execute = false;
        var allowSupplierUpdate = true;
        int? limit = null;
        var createMissing = false;
        var defaultSubCategoryId = 1;
        var defaultUnitId = 1;
        var stage = PurchaseImportStage.All;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--file" when i + 1 < args.Length:
                    input = args[++i];
                    break;
                case "--connection" when i + 1 < args.Length:
                    connection = args[++i];
                    break;
                case "--report" when i + 1 < args.Length:
                    report = args[++i];
                    break;
                case "--template" when i + 1 < args.Length:
                    template = args[++i];
                    break;
                case "--execute":
                    execute = true;
                    break;
                case "--no-supplier-update":
                    allowSupplierUpdate = false;
                    break;
                case "--limit" when i + 1 < args.Length && int.TryParse(args[++i], out var parsedLimit):
                    limit = parsedLimit;
                    break;
                case "--create-missing":
                    createMissing = true;
                    break;
                case "--default-subcategory-id" when i + 1 < args.Length && int.TryParse(args[++i], out var parsedSubCategoryId):
                    defaultSubCategoryId = parsedSubCategoryId;
                    break;
                case "--default-unit-id" when i + 1 < args.Length && int.TryParse(args[++i], out var parsedUnitId):
                    defaultUnitId = parsedUnitId;
                    break;
                case "--stage" when i + 1 < args.Length:
                    stage = PurchaseImportStageParser.Parse(args[++i]);
                    break;
            }
        }

        connection ??= Environment.GetEnvironmentVariable("ROCCOPOS_CONNECTION_STRING");
        return template != null
            ? new ImportOptions(null, null, report, template, false, false, null, false, defaultSubCategoryId, defaultUnitId, stage)
            : string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(connection)
                ? null
                : new ImportOptions(input, connection, report, null, execute, allowSupplierUpdate, limit, createMissing, defaultSubCategoryId, defaultUnitId, stage);
    }
}
