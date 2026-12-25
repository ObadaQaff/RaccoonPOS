using RaccoonWarehouse.Application.Service.Insurance;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Audit;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.FinancialTransactions.DTOs;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.StockTransactions.DTOs;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Application.Service.Sales
{
    public sealed class SaleCheckoutRequest
    {
        public InvoiceWriteDto Invoice { get; init; } = new();
        public PosInsuranceBillingDto? InsuranceDetails { get; init; }
        public CashierSessionReadDto Session { get; init; } = new();
        public Func<int, IEnumerable<StockMovementPostDto>> StockMovementsFactory { get; init; } = _ => Array.Empty<StockMovementPostDto>();

        /// <summary>
        /// After the checkout is committed, queue a refresh of the stock summaries (current stock and
        /// valuation reports) of the products it moved. The POS screen turns it off because it queues
        /// the same refresh itself.
        /// </summary>
        public bool RefreshStockSummaries { get; init; } = true;
    }

    public sealed class SaleCheckoutResult
    {
        public InvoiceWriteDto SavedInvoice { get; init; } = new();
        public InvoiceReadDto? FullInvoice { get; init; }
    }

    public interface ISaleCheckoutService
    {
        Task<Result<SaleCheckoutResult>> CompleteAsync(SaleCheckoutRequest request);
    }

    public sealed class SaleCheckoutService : ISaleCheckoutService
    {
        private readonly IAccountingService? _immediateAccounting;
        private readonly PosInsuranceBillingService? _insuranceBilling;
        private readonly InsuranceReturnService? _insuranceReturns;
        private readonly IInvoiceService _invoiceService;
        private readonly IStockService _stockService;
        private readonly IFinancialTransactionService _financialService;
        private readonly IAccountingOperationService _accountingOperationService;
        private readonly IUOW _uow;
        private readonly IAuditLogService _auditLogService;
        private readonly IPosProductCatalogRefreshQueue? _posProductCatalogRefreshQueue;

        public SaleCheckoutService(
            IInvoiceService invoiceService,
            IStockService stockService,
            IFinancialTransactionService financialService,
            IAccountingOperationService accountingOperationService,
            IUOW uow,
            IAuditLogService auditLogService,
            IPosProductCatalogRefreshQueue? posProductCatalogRefreshQueue = null,
            PosInsuranceBillingService? insuranceBilling = null,
            IAccountingService? immediateAccounting = null,
            InsuranceReturnService? insuranceReturns = null)
        {
            _insuranceReturns = insuranceReturns;
            _immediateAccounting = immediateAccounting;
            _insuranceBilling = insuranceBilling;
            _invoiceService = invoiceService;
            _stockService = stockService;
            _financialService = financialService;
            _accountingOperationService = accountingOperationService;
            _uow = uow;
            _auditLogService = auditLogService;
            _posProductCatalogRefreshQueue = posProductCatalogRefreshQueue;
        }

        public async Task<Result<SaleCheckoutResult>> CompleteAsync(SaleCheckoutRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            var timing = Stopwatch.StartNew();
            var stepTiming = Stopwatch.StartNew();
            InsuranceReturnPlan? insuranceReturn = null;
            void DiscardInsuranceTracking()
            {
                if (request.InsuranceDetails != null || insuranceReturn != null)
                    _insuranceBilling?.DiscardTrackingAfterRollback();
            }
            await using var transaction = await _uow.BeginTransactionAsync();
            try
            {
                var invoice = request.Invoice;
                PosInsuranceBillingDto? insuranceSnapshot = null;
                if (request.InsuranceDetails != null)
                {
                    if (_insuranceBilling == null) throw new InvalidOperationException("Insurance billing is unavailable.");
                    var prepared = await _insuranceBilling.PrepareAsync(invoice, request.InsuranceDetails);
                    if (!prepared.Success || prepared.Data == null)
                    {
                        await transaction.RollbackAsync();
                        DiscardInsuranceTracking();
                        return Result<SaleCheckoutResult>.Fail(prepared.Message);
                    }
                    invoice = prepared.Data.Invoice;
                    insuranceSnapshot = prepared.Data.Snapshot;
                }
                if (_insuranceReturns != null && insuranceSnapshot == null)
                {
                    var preparedReturn = await _insuranceReturns.PrepareAsync(invoice);
                    if (!preparedReturn.Success)
                    {
                        await transaction.RollbackAsync();
                        return Result<SaleCheckoutResult>.Fail(preparedReturn.Message);
                    }
                    insuranceReturn = preparedReturn.Data;
                    if (insuranceReturn != null) invoice = insuranceReturn.Invoice;
                }
                // POS can retain an invoice id after a draft/held invoice was deleted or
                // rolled back. Do not try to update a row that no longer exists.
                if (invoice.Id > 0)
                {
                    var existingInvoiceResult = await _invoiceService.GetAllWriteDtoWithFilteringAndIncludeAsync(
                        row => row.Id == invoice.Id);
                    if (!existingInvoiceResult.Success || existingInvoiceResult.Data?.Any() != true)
                        invoice.Id = 0;
                }

                // A failed checkout can leave an unfinished draft inside the current transaction
                // boundary. Reuse that draft on retry instead of attempting to create the same
                // invoice number again. Completed/posted invoices are never reused here.
                if (invoice.Id <= 0
                    && invoice.IsPOS == true
                    && !string.IsNullOrWhiteSpace(invoice.InvoiceNumber))
                {
                    var draftResult = await _invoiceService.GetAllWriteDtoWithFilteringAndIncludeAsync(
                        row => row.InvoiceNumber == invoice.InvoiceNumber
                            && row.IsPOS == true
                            && row.CasherId == invoice.CasherId
                            && row.CashierSessionId == invoice.CashierSessionId
                            && (row.Status == InvoiceStatus.Draft || row.Status == InvoiceStatus.OnHold));

                    var existingDraft = draftResult.Success ? draftResult.Data?.FirstOrDefault() : null;
                    if (existingDraft != null)
                        invoice.Id = existingDraft.Id;
                }

                TraceInvoiceQuantities("checkout.before_invoice_save", invoice);
                var invoiceResult = invoice.Id > 0
                    ? await _invoiceService.UpdateAsync(invoice)
                    : await _invoiceService.CreateAsync(invoice);
                LogTiming("invoice save", timing, stepTiming);

                if (!invoiceResult.Success || invoiceResult.Data == null)
                {
                    PosPerformanceLogger.WriteCheckoutFailure("invoice save", invoiceResult.Message, DescribeInvoice(invoice));
                    await transaction.RollbackAsync();
                    DiscardInsuranceTracking();
                    return Result<SaleCheckoutResult>.Fail(invoiceResult.Message ?? "Failed to save the invoice.");
                }

                var savedInvoice = invoiceResult.Data;
                var savedInvoiceId = savedInvoice.Id > 0 ? savedInvoice.Id : invoice.Id;
                TraceInvoiceQuantities("checkout.after_invoice_save_input", invoice, savedInvoiceId);
                TraceInvoiceQuantities("checkout.saved_invoice", savedInvoice, savedInvoiceId);
                if (insuranceSnapshot != null || insuranceReturn != null)
                {
                    if (_immediateAccounting == null)
                        throw new InvalidOperationException("Insurance accounting is unavailable.");
                    if (insuranceSnapshot != null)
                        await _insuranceBilling!.SaveCoverageAndClaimAsync(savedInvoice, insuranceSnapshot);
                    else
                        await _insuranceReturns!.ApplyAsync(insuranceReturn!, savedInvoice);
                    // The claim must not commit before its company receivable reaches the ledger.
                    var posting = await _immediateAccounting.PostInvoiceEntryAsync(savedInvoice);
                    if (!posting.Success)
                    {
                        PosPerformanceLogger.WriteCheckoutFailure("insurance accounting", posting.Message, DescribeInvoice(invoice));
                        await transaction.RollbackAsync();
                        DiscardInsuranceTracking();
                        return Result<SaleCheckoutResult>.Fail("Insurance accounting posting failed: " + posting.Message);
                    }
                }
                else if (invoice.DeferAccountingPosting)
                    await _accountingOperationService.EnqueueInvoiceAsync(savedInvoice);
                var stockMovements = request.StockMovementsFactory(savedInvoiceId)?.ToList()
                    ?? new List<StockMovementPostDto>();
                var affectedProductIds = stockMovements
                    .Select(movement => movement.ProductId)
                    .Where(productId => productId > 0)
                    .Distinct()
                    .ToList();
                var movementResult = await _stockService.PostMovementsAsync(
                    stockMovements,
                    refreshCatalog: false,
                    refreshStockSummary: false);
                LogTiming("stock posting", timing, stepTiming);
                if (!movementResult.Success)
                {
                    PosPerformanceLogger.WriteCheckoutFailure("stock posting", movementResult.Message, DescribeInvoice(invoice));
                    await transaction.RollbackAsync();
                    DiscardInsuranceTracking();
                    return Result<SaleCheckoutResult>.Fail(movementResult.Message ?? "Failed to update stock.");
                }

                var paymentAllocations = savedInvoice.Payments?.Where(payment => payment.Amount > 0m).ToList()
                    ?? new List<InvoicePaymentWriteDto>();
                if (paymentAllocations.Count == 0 && savedInvoice.PaymentType.HasValue)
                {
                    paymentAllocations.Add(new InvoicePaymentWriteDto
                    {
                        PaymentType = savedInvoice.PaymentType.Value,
                        Amount = Math.Abs(savedInvoice.TotalAmount)
                    });
                }

                foreach (var payment in paymentAllocations.Where(payment => payment.Amount > 0m && payment.PaymentType is not (PaymentType.Credit or PaymentType.InsuranceReceivable)))
                {
                    await _accountingOperationService.EnqueueFinancialAsync(
                        BuildFinancialPost(savedInvoice, savedInvoiceId, request.Session, payment.PaymentType, payment.Amount),
                        savedInvoice.InvoiceNumber ?? savedInvoiceId.ToString());
                }

                // Persist patient receipt queue rows before committing the insurance transaction.
                if (insuranceSnapshot != null || insuranceReturn != null)
                    await _uow.CommitAsync();
                await transaction.CommitAsync();
                if (request.RefreshStockSummaries)
                {
                    try
                    {
                        // In-memory queue with its own scope: it can never undo or fail a committed checkout.
                        _posProductCatalogRefreshQueue?.Enqueue(affectedProductIds, refreshStockSummary: true);
                    }
                    catch (Exception)
                    {
                        // The checkout is committed; the next movement of the product repairs a missed refresh.
                    }
                }
                TraceInvoiceQuantities("checkout.committed", savedInvoice, savedInvoiceId);
                LogTiming("checkout transaction commit", timing, stepTiming);
                PosPerformanceLogger.Write("checkout total", timing.ElapsedMilliseconds, timing.ElapsedMilliseconds);
                await _auditLogService.WriteAsync(new AuditEvent(
                    "Invoice.Checkout",
                    EntityType: "Invoice",
                    EntityId: savedInvoiceId));

                return Result<SaleCheckoutResult>.Ok(
                    new SaleCheckoutResult
                    {
                        SavedInvoice = savedInvoice,
                        FullInvoice = null
                    },
                    "Sale checkout completed successfully.");
            }
            catch (Exception ex)
            {
                PosPerformanceLogger.WriteCheckoutFailure(
                    "exception", $"{ex.GetType().Name}: {ex.Message}", DescribeInvoice(request.Invoice));
                await transaction.RollbackAsync();
                DiscardInsuranceTracking();
                throw;
            }
        }

        private static string DescribeInvoice(InvoiceWriteDto? invoice)
        {
            if (invoice == null)
                return "invoice=-";

            var lines = string.Join(" | ", (invoice.InvoiceLines ?? Enumerable.Empty<RaccoonWarehouse.Domain.InvoiceLines.DTOs.InvoiceLineWriteDto>())
                .Select(line => FormattableString.Invariant(
                    $"product={line.ProductId},unit={line.ProductUnitId},qty={line.Quantity},base={line.BaseQuantity},price={line.UnitPrice},lot={line.PreferredStockLotId}")));
            return $"invoice_number={invoice.InvoiceNumber}\ttype={invoice.InvoiceType}\tlines={lines}";
        }

        private static FinancialPostDto BuildFinancialPost(
            InvoiceWriteDto invoice,
            int invoiceId,
            CashierSessionReadDto session,
            PaymentType paymentType,
            decimal amount)
        {
            return new FinancialPostDto
            {
                Direction = ResolveDirection(invoice.InvoiceType, invoice.TotalAmount),
                Method = MapPaymentMethod(paymentType),
                Amount = Math.Abs(amount),
                TransactionDate = DateTime.Now,
                SourceType = MapSourceTypeByInvoiceType(invoice.InvoiceType),
                SourceId = invoiceId,
                CashierSessionId = session.Id,
                CashierId = session.CashierId,
                Notes = string.IsNullOrWhiteSpace(invoice.Notes)
                    ? $"{invoice.InvoiceType} Invoice #{invoice.InvoiceNumber}"
                    : $"{invoice.InvoiceType} Invoice #{invoice.InvoiceNumber} | {invoice.Notes}"
            };
        }

        private static FinancialSourceType MapSourceTypeByInvoiceType(InvoiceType invoiceType)
        {
            return invoiceType switch
            {
                InvoiceType.Sale => FinancialSourceType.PosSaleInvoice,
                InvoiceType.Return => FinancialSourceType.SaleReturn,
                InvoiceType.PurchaseReturn => FinancialSourceType.PurchaseReturn,
                InvoiceType.Exchange => FinancialSourceType.PosSaleInvoice,
                _ => FinancialSourceType.Manual
            };
        }

        private static TransactionDirection ResolveDirection(InvoiceType invoiceType, decimal totalAmount)
        {
            if (invoiceType == InvoiceType.Return)
                return totalAmount >= 0 ? TransactionDirection.In : TransactionDirection.Out;

            if (invoiceType == InvoiceType.PurchaseReturn)
                return TransactionDirection.In;

            if (invoiceType == InvoiceType.Exchange)
                return totalAmount >= 0 ? TransactionDirection.In : TransactionDirection.Out;

            return TransactionDirection.In;
        }

        private static PaymentMethod MapPaymentMethod(PaymentType paymentType)
        {
            return paymentType switch
            {
                PaymentType.Cash => PaymentMethod.Cash,
                PaymentType.Visa => PaymentMethod.Visa,
                PaymentType.Master => PaymentMethod.Master,
                PaymentType.Debit => PaymentMethod.BankTransfer,
                PaymentType.Check => PaymentMethod.Check,
                PaymentType.MobilePayment => PaymentMethod.MobilePayment,
                PaymentType.Credit => PaymentMethod.Credit,
                PaymentType.InsuranceReceivable => PaymentMethod.Credit,
                _ => PaymentMethod.Cash
            };
        }

        [Conditional("DEBUG")]
        private static void TraceInvoiceQuantities(string stage, InvoiceWriteDto invoice, int? invoiceId = null)
        {
            if (invoice.IsPOS != true || invoice.InvoiceLines == null)
                return;

            foreach (var line in invoice.InvoiceLines)
            {
                PosPerformanceLogger.WriteQuantityTrace(stage, line.ProductId, line.ProductUnitId,
                    line.Quantity, line.BaseQuantity, line.QuantityPerUnitSnapshot,
                    $"invoice_number={invoice.InvoiceNumber}\tinvoice_id={invoiceId ?? invoice.Id}\tpartial_resolved={line.PartialSaleResolved}\tparts_per_unit={line.ProductUnit?.FractionalPartsPerUnit}\tlot_id={line.PreferredStockLotId}");
            }
        }

        private static void LogTiming(string step, Stopwatch totalTiming, Stopwatch stepTiming)
        {
            var stepMilliseconds = stepTiming.ElapsedMilliseconds;
            var totalMilliseconds = totalTiming.ElapsedMilliseconds;
            PosPerformanceLogger.Write(step, stepMilliseconds, totalMilliseconds);
            Debug.WriteLine($"[POS timing] {step}: {stepMilliseconds} ms (total {totalMilliseconds} ms)");
            stepTiming.Restart();
        }
    }
}
