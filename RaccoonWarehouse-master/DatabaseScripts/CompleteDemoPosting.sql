/* Completes the existing DEMO- sales seed with purchases, stock, and journals. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-%')
    THROW 51100, 'The DEMO- sales seed must exist first.', 1;
IF EXISTS (SELECT 1 FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-PUR-%')
    THROW 51101, 'Demo purchase seed marker already exists. No rows were changed.', 1;
IF EXISTS (SELECT 1 FROM dbo.StockTransaction WHERE ReferenceNumber LIKE N'DEMO-%')
    THROW 51102, 'Demo stock transactions already exist. No rows were changed.', 1;
IF EXISTS (SELECT 1 FROM dbo.JournalEntries WHERE EntryNumber LIKE N'DEMO-JE-%')
    THROW 51103, 'Demo journal marker already exists. No rows were changed.', 1;

DECLARE @CreatedBy int = (SELECT TOP (1) Id FROM dbo.[User] ORDER BY Id);
DECLARE @SupplierId int = (SELECT TOP (1) Id FROM dbo.[User] WHERE Role = 3 ORDER BY Id);
IF @SupplierId IS NULL SET @SupplierId = @CreatedBy;

CREATE TABLE #Products
(
    RowNumber int NOT NULL PRIMARY KEY, ProductId int NOT NULL, ProductUnitId int NOT NULL,
    SalePrice decimal(18,6) NOT NULL, PurchasePrice decimal(18,6) NOT NULL,
    QuantityPerUnit decimal(18,6) NOT NULL, TaxRate decimal(18,6) NOT NULL, TaxExempt bit NOT NULL
);
CREATE TABLE #PurchasePlan
(
    PurchaseOrdinal int NOT NULL PRIMARY KEY, InvoiceNumber nvarchar(100) NOT NULL,
    InvoiceDate datetime2 NOT NULL, PaymentType int NOT NULL
);
CREATE TABLE #PurchaseInvoices
(
    PurchaseOrdinal int NULL, InvoiceId int NOT NULL, InvoiceNumber nvarchar(100) NOT NULL
);
CREATE TABLE #Lots
(
    ProductId int NOT NULL, ProductUnitId int NOT NULL, StockLotId int NOT NULL,
    QuantityPerUnit decimal(18,6) NOT NULL, PurchasePrice decimal(18,6) NOT NULL,
    SalePrice decimal(18,6) NOT NULL, PRIMARY KEY (ProductId, ProductUnitId)
);
CREATE TABLE #NetStock
(
    ProductId int NOT NULL, ProductUnitId int NOT NULL, NetQuantity decimal(18,6) NOT NULL,
    PurchasePrice decimal(18,6) NOT NULL, SalePrice decimal(18,6) NOT NULL,
    PRIMARY KEY (ProductId, ProductUnitId)
);

INSERT INTO #Products
    (RowNumber, ProductId, ProductUnitId, SalePrice, PurchasePrice, QuantityPerUnit, TaxRate, TaxExempt)
SELECT TOP (100)
    ROW_NUMBER() OVER (ORDER BY p.Id, pu.Id), p.Id, pu.Id, pu.SalePrice, pu.PurchasePrice,
    CASE WHEN pu.QuantityPerUnit <= 0 THEN 1 ELSE pu.QuantityPerUnit END,
    COALESCE(p.TaxRate, 0), COALESCE(p.TaxExempt, 0)
FROM dbo.Product AS p
INNER JOIN dbo.ProductUnit AS pu ON pu.ProductId = p.Id
WHERE p.IsDeleted = 0
ORDER BY p.Id, pu.Id;

;WITH Numbers AS
(
    SELECT TOP (100) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
)
INSERT INTO #PurchasePlan (PurchaseOrdinal, InvoiceNumber, InvoiceDate, PaymentType)
SELECT N, CONCAT(N'DEMO-PUR-', RIGHT(CONCAT(N'000', N), 3)),
    DATEADD(DAY, -1, DATEADD(MINUTE, 8 * 60, CAST(DATEADD(DAY, -N, CAST(GETDATE() AS date)) AS datetime2))),
    2
FROM Numbers;

INSERT INTO dbo.Invoice
(
    InvoiceNumber, FalconInvoiceNumber, OriginalInvoiceId, InvoiceType, PaymentType, CasherId,
    SupplierId, CustomerId, IsInsuranceSale, PatientResponsibility, InsuranceResponsibility,
    UserId, DelegateId, VoucherId, BranchId, WarehouseId, CurrencyId, ExchangeRate,
    DocumentDate, DueDate, ReferenceNumber, PostingStatus, CreatedBy, UpdatedBy, TotalAmount,
    Notes, CashierSessionId, Status, IsPOS, OpenedAt, ClosedAt, HeldColor, DiscountAmount,
    SubTotal, TotalTax, TotalCOGS, GrossProfit, NetSales, JordanEInvoiceStatus,
    JordanEInvoiceAttemptCount, CreatedDate, UpdatedDate, CostPriceIncludesTax
)
OUTPUT NULL, inserted.Id, inserted.InvoiceNumber
INTO #PurchaseInvoices (PurchaseOrdinal, InvoiceId, InvoiceNumber)
SELECT pp.InvoiceNumber, NULL, NULL, 2, pp.PaymentType, @CreatedBy,
    @SupplierId, NULL, 0, 0, 0, NULL, NULL, NULL, NULL, NULL, NULL, 1,
    pp.InvoiceDate, pp.InvoiceDate, pp.InvoiceNumber, 1, @CreatedBy, @CreatedBy,
    totals.TotalAmount, N'Performance test demo purchase invoice', NULL, 1, 0,
    pp.InvoiceDate, pp.InvoiceDate, NULL, 0, totals.SubTotal, totals.TotalTax,
    totals.SubTotal, 0, 0, 0, 0, pp.InvoiceDate, pp.InvoiceDate, 0
FROM #PurchasePlan AS pp
CROSS APPLY
(
    SELECT SUM(CONVERT(decimal(18,6), 1000) * p.PurchasePrice) AS SubTotal,
        SUM(CONVERT(decimal(18,6), 1000) * p.PurchasePrice * p.TaxRate / 100) AS TotalTax,
        SUM(CONVERT(decimal(18,6), 1000) * p.PurchasePrice * (1 + p.TaxRate / 100)) AS TotalAmount
    FROM #Products AS p
    WHERE p.RowNumber IN
    (
        ((pp.PurchaseOrdinal - 1) % (SELECT COUNT(*) FROM #Products)) + 1,
        ( pp.PurchaseOrdinal      % (SELECT COUNT(*) FROM #Products)) + 1,
        ((pp.PurchaseOrdinal + 1) % (SELECT COUNT(*) FROM #Products)) + 1
    )
) AS totals;

UPDATE pi SET PurchaseOrdinal = pp.PurchaseOrdinal
FROM #PurchaseInvoices AS pi INNER JOIN #PurchasePlan AS pp ON pp.InvoiceNumber = pi.InvoiceNumber;

INSERT INTO dbo.InvoiceLine
(
    InvoiceId, OriginalInvoiceId, ProductId, ProductUnitId, Quantity, LineDiscountAmount, FreeQuantity,
    BonusRatio, BonusPercentage, PurchaseAcquisitionCost, SourcePurchaseLineId, QuantityPerUnitSnapshot,
    BaseQuantity, UnitPrice, ExpiryDate, UnitCost, TaxExempt, TaxRate, TaxAmount, LineSubTotal,
    Profit, ProfitBeforeTax, CreatedDate, UpdatedDate
)
SELECT pi.InvoiceId, NULL, p.ProductId, p.ProductUnitId, 1000, 0, 0, NULL, NULL, NULL, NULL,
    p.QuantityPerUnit, 1000 * p.QuantityPerUnit, p.PurchasePrice, DATEADD(YEAR, 2, SYSUTCDATETIME()),
    p.PurchasePrice, p.TaxExempt, p.TaxRate, 1000 * p.PurchasePrice * p.TaxRate / 100,
    1000 * p.PurchasePrice, 0, 0, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM #PurchaseInvoices AS pi
INNER JOIN #PurchasePlan AS pp ON pp.PurchaseOrdinal = pi.PurchaseOrdinal
INNER JOIN #Products AS p ON p.RowNumber IN
(
    ((pp.PurchaseOrdinal - 1) % (SELECT COUNT(*) FROM #Products)) + 1,
    ( pp.PurchaseOrdinal      % (SELECT COUNT(*) FROM #Products)) + 1,
    ((pp.PurchaseOrdinal + 1) % (SELECT COUNT(*) FROM #Products)) + 1
);

INSERT INTO dbo.StockLot
(
    ProductId, ProductUnitId, Quantity, RemainingQuantity, QuantityPerUnitSnapshot,
    BaseQuantity, RemainingBaseQuantity, PurchasePrice, PurchaseAcquisitionCost,
    SourcePurchaseLineId, SalePrice, ExpiryDate, Notes, Status, CreatedDate, UpdatedDate
)
OUTPUT inserted.ProductId, inserted.ProductUnitId, inserted.Id, inserted.QuantityPerUnitSnapshot,
    inserted.PurchasePrice, inserted.SalePrice
INTO #Lots (ProductId, ProductUnitId, StockLotId, QuantityPerUnit, PurchasePrice, SalePrice)
SELECT il.ProductId, il.ProductUnitId, SUM(il.Quantity), SUM(il.Quantity), MAX(il.QuantityPerUnitSnapshot),
    SUM(il.BaseQuantity), SUM(il.BaseQuantity), AVG(il.UnitCost), SUM(il.Quantity * il.UnitCost), MIN(il.Id), AVG(pu.SalePrice),
    DATEADD(YEAR, 2, SYSUTCDATETIME()), N'Performance test demo purchase stock', 1,
    SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.InvoiceLine AS il
INNER JOIN #PurchaseInvoices AS pi ON pi.InvoiceId = il.InvoiceId
INNER JOIN dbo.ProductUnit AS pu ON pu.Id = il.ProductUnitId
GROUP BY il.ProductId, il.ProductUnitId;

INSERT INTO dbo.StockTransaction
(
    ProductId, ProductUnitId, StockId, WarehouseId, StockLotId, StockAdjustmentId, StockDocumentId,
    Quantity, QuantityPerUnitSnapshot, BaseQuantity, UnitPrice, ExpiryDate, TransactionType,
    InvoiceId, VoucherId, CasherId, CashierSessionId, CustomerId, BranchId, TransactionDate,
    Notes, ReferenceNumber, SourceType, SourceId, CreatedBy, CreatedDate, UpdatedDate
)
SELECT il.ProductId, il.ProductUnitId, NULL, NULL, l.StockLotId, NULL, NULL, il.Quantity,
    il.QuantityPerUnitSnapshot, il.BaseQuantity, il.UnitCost, il.ExpiryDate, 2, il.InvoiceId,
    NULL, NULL, NULL, NULL, NULL, i.CreatedDate, N'Demo purchase receipt', i.InvoiceNumber,
    2, il.InvoiceId, @CreatedBy, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.InvoiceLine AS il
INNER JOIN #PurchaseInvoices AS pi ON pi.InvoiceId = il.InvoiceId
INNER JOIN dbo.Invoice AS i ON i.Id = il.InvoiceId
INNER JOIN #Lots AS l ON l.ProductId = il.ProductId AND l.ProductUnitId = il.ProductUnitId;

INSERT INTO #NetStock (ProductId, ProductUnitId, NetQuantity, PurchasePrice, SalePrice)
SELECT l.ProductId, l.ProductUnitId,
    l.Quantity - COALESCE((SELECT SUM(il.Quantity) FROM dbo.InvoiceLine AS il INNER JOIN dbo.Invoice AS i ON i.Id = il.InvoiceId WHERE i.InvoiceNumber LIKE N'DEMO-%' AND i.InvoiceType = 0 AND il.ProductId = l.ProductId AND il.ProductUnitId = l.ProductUnitId), 0),
    l.PurchasePrice, l.SalePrice
FROM
(
    SELECT il.ProductId, il.ProductUnitId, SUM(il.Quantity) AS Quantity,
        AVG(il.UnitCost) AS PurchasePrice, AVG(il.UnitPrice) AS SalePrice
    FROM dbo.InvoiceLine AS il INNER JOIN #PurchaseInvoices AS pi ON pi.InvoiceId = il.InvoiceId
    GROUP BY il.ProductId, il.ProductUnitId
) AS l;

INSERT INTO dbo.Stock
    (WarehouseId, ProductId, ProductUnitId, Quantity, PurchasePrice, SalePrice, LastMovementDate, CreatedDate, UpdatedDate)
SELECT NULL, n.ProductId, n.ProductUnitId, n.NetQuantity, n.PurchasePrice, n.SalePrice, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME()
FROM #NetStock AS n
WHERE NOT EXISTS (SELECT 1 FROM dbo.Stock AS s WHERE s.WarehouseId IS NULL AND s.ProductId = n.ProductId AND s.ProductUnitId = n.ProductUnitId);

UPDATE s SET s.Quantity = s.Quantity + n.NetQuantity, s.PurchasePrice = n.PurchasePrice,
    s.SalePrice = n.SalePrice, s.LastMovementDate = SYSUTCDATETIME(), s.UpdatedDate = SYSUTCDATETIME()
FROM dbo.Stock AS s
INNER JOIN #NetStock AS n ON n.ProductId = s.ProductId AND n.ProductUnitId = s.ProductUnitId
WHERE s.WarehouseId IS NULL;

INSERT INTO dbo.StockTransaction
(
    ProductId, ProductUnitId, StockId, WarehouseId, StockLotId, StockAdjustmentId, StockDocumentId,
    Quantity, QuantityPerUnitSnapshot, BaseQuantity, UnitPrice, ExpiryDate, TransactionType,
    InvoiceId, VoucherId, CasherId, CashierSessionId, CustomerId, BranchId, TransactionDate,
    Notes, ReferenceNumber, SourceType, SourceId, CreatedBy, CreatedDate, UpdatedDate
)
SELECT il.ProductId, il.ProductUnitId, s.Id, NULL, l.StockLotId, NULL, NULL,
    -il.Quantity, il.QuantityPerUnitSnapshot, -il.BaseQuantity, il.UnitCost, il.ExpiryDate, 0,
    i.Id, NULL, i.CasherId, i.CashierSessionId, i.CustomerId, i.BranchId, i.CreatedDate,
    N'Demo sale stock issue', i.InvoiceNumber, 2, i.Id, @CreatedBy, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.Invoice AS i
INNER JOIN dbo.InvoiceLine AS il ON il.InvoiceId = i.Id
INNER JOIN #Lots AS l ON l.ProductId = il.ProductId AND l.ProductUnitId = il.ProductUnitId
LEFT JOIN dbo.Stock AS s ON s.WarehouseId IS NULL AND s.ProductId = il.ProductId AND s.ProductUnitId = il.ProductUnitId
WHERE i.InvoiceNumber LIKE N'DEMO-%' AND i.InvoiceType = 0;

UPDATE sl SET sl.RemainingQuantity = sl.Quantity - COALESCE((SELECT SUM(il.Quantity) FROM dbo.InvoiceLine AS il INNER JOIN dbo.Invoice AS i ON i.Id = il.InvoiceId WHERE i.InvoiceNumber LIKE N'DEMO-%' AND i.InvoiceType = 0 AND il.ProductId = sl.ProductId AND il.ProductUnitId = sl.ProductUnitId), 0),
    sl.RemainingBaseQuantity = sl.BaseQuantity - COALESCE((SELECT SUM(il.BaseQuantity) FROM dbo.InvoiceLine AS il INNER JOIN dbo.Invoice AS i ON i.Id = il.InvoiceId WHERE i.InvoiceNumber LIKE N'DEMO-%' AND i.InvoiceType = 0 AND il.ProductId = sl.ProductId AND il.ProductUnitId = sl.ProductUnitId), 0),
    sl.UpdatedDate = SYSUTCDATETIME()
FROM dbo.StockLot AS sl INNER JOIN #Lots AS l ON l.StockLotId = sl.Id;

INSERT INTO dbo.JournalEntries
(
    EntryNumber, EntryDate, Description, Status, IsDraft, SourceType, SourceId, ReferenceType,
    ReferenceId, ReferenceNumber, Notes, FiscalYearId, AccountingPeriodId, BranchId, WarehouseId,
    CashierSessionId, CurrencyId, CreatedBy, UpdatedBy, ApprovedBy, ApprovedAt, CreatedDate, UpdatedDate
)
SELECT CONCAT(N'DEMO-JE-P-', RIGHT(CONCAT(N'000', pp.PurchaseOrdinal), 3)), i.CreatedDate,
    N'Demo purchase invoice posting', 2, 0, 2, i.Id, N'Invoice', i.Id, i.InvoiceNumber,
    N'Performance test demo posting', (SELECT TOP (1) Id FROM dbo.FiscalYears ORDER BY Id DESC),
    (SELECT TOP (1) Id FROM dbo.AccountingPeriods ORDER BY Id DESC), NULL, NULL, NULL, NULL,
    @CreatedBy, @CreatedBy, @CreatedBy, i.CreatedDate, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM #PurchaseInvoices AS pi INNER JOIN #PurchasePlan AS pp ON pp.PurchaseOrdinal = pi.PurchaseOrdinal
INNER JOIN dbo.Invoice AS i ON i.Id = pi.InvoiceId;

INSERT INTO dbo.JournalEntryLines
    (JournalEntryId, AccountId, LineNumber, Debit, Credit, Description, SupplierId, InvoiceId, ReferenceType, ReferenceId, CreatedDate, UpdatedDate)
SELECT je.Id, x.AccountId, x.LineNumber, x.Debit, x.Credit, N'Demo purchase posting', @SupplierId, i.Id, N'Invoice', i.Id, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.JournalEntries AS je
INNER JOIN dbo.Invoice AS i ON i.Id = je.SourceId AND i.InvoiceNumber LIKE N'DEMO-PUR-%'
CROSS APPLY
(
    SELECT 15 AS AccountId, 1 AS LineNumber, i.SubTotal AS Debit, CONVERT(decimal(18,6), 0) AS Credit
    UNION ALL SELECT 16, 2, i.TotalTax, 0
    UNION ALL SELECT 19, 3, 0, i.TotalAmount
) AS x
WHERE je.EntryNumber LIKE N'DEMO-JE-P-%';

INSERT INTO dbo.JournalEntries
(
    EntryNumber, EntryDate, Description, Status, IsDraft, SourceType, SourceId, ReferenceType,
    ReferenceId, ReferenceNumber, Notes, FiscalYearId, AccountingPeriodId, BranchId, WarehouseId,
    CashierSessionId, CurrencyId, CreatedBy, UpdatedBy, ApprovedBy, ApprovedAt, CreatedDate, UpdatedDate
)
SELECT CONCAT(N'DEMO-JE-S-', RIGHT(CONCAT(N'00000', CONVERT(nvarchar(20), ROW_NUMBER() OVER (ORDER BY i.Id))), 5)), i.CreatedDate,
    N'Demo sales invoice posting', 2, 0, 2, i.Id, N'Invoice', i.Id, i.InvoiceNumber,
    N'Performance test demo posting', (SELECT TOP (1) Id FROM dbo.FiscalYears ORDER BY Id DESC),
    (SELECT TOP (1) Id FROM dbo.AccountingPeriods ORDER BY Id DESC), i.BranchId, i.WarehouseId,
    i.CashierSessionId, i.CurrencyId, @CreatedBy, @CreatedBy, @CreatedBy, i.CreatedDate,
    SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.Invoice AS i WHERE i.InvoiceNumber LIKE N'DEMO-%' AND i.InvoiceType = 0;

INSERT INTO dbo.JournalEntryLines
    (JournalEntryId, AccountId, LineNumber, Debit, Credit, Description, CashierId, InvoiceId, ReferenceType, ReferenceId, CreatedDate, UpdatedDate)
SELECT je.Id, x.AccountId, x.LineNumber, x.Debit, x.Credit, N'Demo sales posting', NULL, i.Id, N'Invoice', i.Id, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.JournalEntries AS je
INNER JOIN dbo.Invoice AS i ON i.Id = je.SourceId AND i.InvoiceNumber LIKE N'DEMO-%' AND i.InvoiceType = 0
CROSS APPLY
(
    SELECT CASE WHEN i.PaymentType = 7 THEN 35 ELSE 34 END AS AccountId, 1 AS LineNumber, i.TotalAmount AS Debit, CONVERT(decimal(18,6), 0) AS Credit
    UNION ALL SELECT 24, 2, 0, i.SubTotal
    UNION ALL SELECT 38, 3, 0, i.TotalTax
    UNION ALL SELECT 29, 4, i.TotalCOGS, 0
    UNION ALL SELECT 15, 5, 0, i.TotalCOGS
) AS x
WHERE je.EntryNumber LIKE N'DEMO-JE-S-%';

UPDATE dbo.Invoice SET PostingStatus = 3 WHERE InvoiceNumber LIKE N'DEMO-%';

IF (SELECT COUNT(*) FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-PUR-%') <> 100 THROW 51104, 'Purchase invoice count validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.StockTransaction WHERE ReferenceNumber LIKE N'DEMO-%') < 30000 THROW 51105, 'Stock transaction validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.JournalEntries WHERE EntryNumber LIKE N'DEMO-JE-%') <> 10100 THROW 51106, 'Journal entry count validation failed.', 1;
IF EXISTS (SELECT 1 FROM dbo.JournalEntries je WHERE je.EntryNumber LIKE N'DEMO-JE-%' AND ABS((SELECT SUM(Debit - Credit) FROM dbo.JournalEntryLines jl WHERE jl.JournalEntryId = je.Id)) > 0.01)
    THROW 51107, 'A demo journal entry is not balanced.', 1;

COMMIT TRANSACTION;

SELECT
    (SELECT COUNT(*) FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-PUR-%') AS DemoPurchaseInvoices,
    (SELECT COUNT(*) FROM dbo.StockLot WHERE Notes = N'Performance test demo purchase stock') AS DemoStockLots,
    (SELECT COUNT(*) FROM dbo.StockTransaction WHERE ReferenceNumber LIKE N'DEMO-%') AS DemoStockTransactions,
    (SELECT COUNT(*) FROM dbo.JournalEntries WHERE EntryNumber LIKE N'DEMO-JE-%') AS DemoJournalEntries,
    (SELECT COUNT(*) FROM dbo.JournalEntryLines jl INNER JOIN dbo.JournalEntries je ON je.Id = jl.JournalEntryId WHERE je.EntryNumber LIKE N'DEMO-JE-%') AS DemoJournalLines;
