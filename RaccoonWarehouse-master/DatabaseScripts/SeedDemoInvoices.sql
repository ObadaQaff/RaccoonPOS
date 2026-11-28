/* ROCCOPOS performance-test seed: 100 shifts, 10,000 invoices, 30,000 lines, 10,000 payments. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-%')
    THROW 51000, 'Demo seed marker already exists. No rows were changed.', 1;
IF (SELECT COUNT(*) FROM dbo.[User]) = 0
    THROW 51001, 'At least one existing user is required.', 1;
IF (SELECT COUNT(*) FROM dbo.Product p INNER JOIN dbo.ProductUnit pu ON pu.ProductId = p.Id WHERE p.IsDeleted = 0) < 3
    THROW 51002, 'At least three active products with product units are required.', 1;

CREATE TABLE #DemoCashiers (RowNumber int NOT NULL PRIMARY KEY, UserId int NOT NULL);
CREATE TABLE #DemoProducts
(
    RowNumber int NOT NULL PRIMARY KEY, ProductId int NOT NULL, ProductUnitId int NOT NULL,
    SalePrice decimal(18,6) NOT NULL, PurchasePrice decimal(18,6) NOT NULL,
    QuantityPerUnit decimal(18,6) NOT NULL, TaxRate decimal(18,6) NOT NULL, TaxExempt bit NOT NULL
);
CREATE TABLE #DemoSessions
(
    SessionOrdinal int NOT NULL PRIMARY KEY, SessionId int NOT NULL, CashierId int NOT NULL,
    OpenedAt datetime2 NOT NULL, ClosedAt datetime2 NOT NULL
);
CREATE TABLE #InsertedSessions
(
    SessionId int NOT NULL, CashierId int NOT NULL, OpenedAt datetime2 NOT NULL, ClosedAt datetime2 NOT NULL
);
CREATE TABLE #InvoicePlan
(
    InvoiceOrdinal int NOT NULL PRIMARY KEY, SessionOrdinal int NOT NULL, InvoiceNumber nvarchar(100) NOT NULL,
    CashierId int NOT NULL, OpenedAt datetime2 NOT NULL, ClosedAt datetime2 NOT NULL, PaymentType int NOT NULL
);
CREATE TABLE #LinePlan
(
    InvoiceOrdinal int NOT NULL, LineOrdinal int NOT NULL, ProductId int NOT NULL, ProductUnitId int NOT NULL,
    Quantity decimal(18,6) NOT NULL, UnitPrice decimal(18,6) NOT NULL, UnitCost decimal(18,6) NOT NULL,
    QuantityPerUnit decimal(18,6) NOT NULL, TaxRate decimal(18,6) NOT NULL, TaxExempt bit NOT NULL,
    PRIMARY KEY (InvoiceOrdinal, LineOrdinal)
);
CREATE TABLE #DemoInvoices
(
    InvoiceOrdinal int NULL, InvoiceId int NOT NULL, InvoiceNumber nvarchar(100) NOT NULL
);

INSERT INTO #DemoCashiers (RowNumber, UserId)
SELECT ROW_NUMBER() OVER (ORDER BY u.Id), u.Id FROM dbo.[User] AS u;

INSERT INTO #DemoProducts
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
), SessionPlan AS
(
    SELECT n.N AS SessionOrdinal, c.UserId AS CashierId,
        DATEADD(MINUTE, 8 * 60, CAST(DATEADD(DAY, -n.N, CAST(GETDATE() AS date)) AS datetime2)) AS OpenedAt,
        DATEADD(MINUTE, 16 * 60, CAST(DATEADD(DAY, -n.N, CAST(GETDATE() AS date)) AS datetime2)) AS ClosedAt
    FROM Numbers AS n
    INNER JOIN #DemoCashiers AS c ON c.RowNumber = ((n.N - 1) % (SELECT COUNT(*) FROM #DemoCashiers)) + 1
)
INSERT INTO dbo.CashierSession
(
    CashierId, SessionNumber, BranchId, OpenedAt, ClosedAt, StatrBalance, EndingBalance,
    ExpectedClosingBalance, DifferenceAmount, ExpectedVisa, CountedVisa, VisaDifference,
    ClosingNotes, ClosedBy, SettlementCalculatedAt, SettlementCountedCash, SettlementCountedVisa,
    SettlementExpectedCash, SettlementExpectedVisa, SettlementCashDifference, SettlementVisaDifference,
    SettlementLocked, Status, CreatedBy, UpdatedBy, CreatedDate, UpdatedDate
)
OUTPUT inserted.Id, inserted.CashierId, inserted.OpenedAt, inserted.ClosedAt
INTO #InsertedSessions (SessionId, CashierId, OpenedAt, ClosedAt)
SELECT sp.CashierId, CONCAT(N'DEMO-SHIFT-', RIGHT(CONCAT(N'000', sp.SessionOrdinal), 3)), NULL,
    sp.OpenedAt, sp.ClosedAt, 0, 0, 0, 0, 0, 0, 0, N'Performance test demo shift',
    sp.CashierId, sp.ClosedAt, 0, 0, 0, 0, 0, 0, 1, 1, sp.CashierId, sp.CashierId,
    SYSUTCDATETIME(), SYSUTCDATETIME()
FROM SessionPlan AS sp;

INSERT INTO #DemoSessions (SessionOrdinal, SessionId, CashierId, OpenedAt, ClosedAt)
SELECT CONVERT(int, REPLACE(s.SessionNumber, N'DEMO-SHIFT-', N'')), x.SessionId, x.CashierId, x.OpenedAt, x.ClosedAt
FROM dbo.CashierSession AS s
INNER JOIN #InsertedSessions AS x ON x.SessionId = s.Id;

;WITH Numbers AS
(
    SELECT TOP (10000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
), InvoicePlan AS
(
    SELECT n.N AS InvoiceOrdinal, ((n.N - 1) / 100) + 1 AS SessionOrdinal,
        ds.CashierId, DATEADD(SECOND, ((n.N - 1) % 100) * 240, ds.OpenedAt) AS OpenedAt,
        DATEADD(SECOND, ((n.N - 1) % 100) * 240 + 90, ds.OpenedAt) AS ClosedAt,
        CASE WHEN n.N % 5 = 0 THEN 7 ELSE 1 END AS PaymentType
    FROM Numbers AS n
    INNER JOIN #DemoSessions AS ds ON ds.SessionOrdinal = ((n.N - 1) / 100) + 1
)
INSERT INTO #InvoicePlan
    (InvoiceOrdinal, SessionOrdinal, InvoiceNumber, CashierId, OpenedAt, ClosedAt, PaymentType)
SELECT InvoiceOrdinal, SessionOrdinal, CONCAT(N'DEMO-INV-', RIGHT(CONCAT(N'00000', InvoiceOrdinal), 5)),
    CashierId, OpenedAt, ClosedAt, PaymentType FROM InvoicePlan;

INSERT INTO #LinePlan
    (InvoiceOrdinal, LineOrdinal, ProductId, ProductUnitId, Quantity, UnitPrice, UnitCost, QuantityPerUnit, TaxRate, TaxExempt)
SELECT ip.InvoiceOrdinal, line.LineOrdinal, p.ProductId, p.ProductUnitId, line.Quantity,
    p.SalePrice, p.PurchasePrice, p.QuantityPerUnit, p.TaxRate, p.TaxExempt
FROM #InvoicePlan AS ip
CROSS APPLY
(
    SELECT v.LineOrdinal, v.ProductRow, v.Quantity
    FROM (VALUES
        (1, ((ip.InvoiceOrdinal - 1) % (SELECT COUNT(*) FROM #DemoProducts)) + 1, CONVERT(decimal(18,6), (ip.InvoiceOrdinal % 3) + 1)),
        (2, ( ip.InvoiceOrdinal      % (SELECT COUNT(*) FROM #DemoProducts)) + 1, CONVERT(decimal(18,6), 1)),
        (3, ((ip.InvoiceOrdinal + 1) % (SELECT COUNT(*) FROM #DemoProducts)) + 1, CONVERT(decimal(18,6), 1))
    ) AS v(LineOrdinal, ProductRow, Quantity)
) AS line
INNER JOIN #DemoProducts AS p ON p.RowNumber = line.ProductRow;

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
OUTPUT NULL, inserted.Id, inserted.InvoiceNumber INTO #DemoInvoices (InvoiceOrdinal, InvoiceId, InvoiceNumber)
SELECT ip.InvoiceNumber, NULL, NULL, 0, ip.PaymentType, ip.CashierId, NULL, NULL, 0, 0, 0,
    NULL, NULL, NULL, NULL, NULL, NULL, 1, ip.ClosedAt, ip.ClosedAt, ip.InvoiceNumber, 1,
    ip.CashierId, ip.CashierId, totals.TotalAmount, N'Performance test demo invoice', ds.SessionId,
    1, 1, ip.OpenedAt, ip.ClosedAt, NULL, 0, totals.SubTotal, totals.TotalTax, totals.TotalCOGS,
    totals.GrossProfit, totals.SubTotal, 0, 0, ip.ClosedAt, ip.ClosedAt, 0
FROM #InvoicePlan AS ip
INNER JOIN #DemoSessions AS ds ON ds.SessionOrdinal = ip.SessionOrdinal
CROSS APPLY
(
    SELECT SUM(lp.Quantity * lp.UnitPrice) AS SubTotal,
        SUM(lp.Quantity * lp.UnitPrice * lp.TaxRate / 100) AS TotalTax,
        SUM(lp.Quantity * lp.UnitCost) AS TotalCOGS,
        SUM(lp.Quantity * (lp.UnitPrice - lp.UnitCost)) AS GrossProfit,
        SUM(lp.Quantity * lp.UnitPrice * (1 + lp.TaxRate / 100)) AS TotalAmount
    FROM #LinePlan AS lp WHERE lp.InvoiceOrdinal = ip.InvoiceOrdinal
) AS totals;

UPDATE di SET InvoiceOrdinal = ip.InvoiceOrdinal
FROM #DemoInvoices AS di INNER JOIN #InvoicePlan AS ip ON ip.InvoiceNumber = di.InvoiceNumber;

INSERT INTO dbo.InvoiceLine
(
    InvoiceId, OriginalInvoiceId, ProductId, ProductUnitId, Quantity, LineDiscountAmount, FreeQuantity,
    BonusRatio, BonusPercentage, PurchaseAcquisitionCost, SourcePurchaseLineId, QuantityPerUnitSnapshot,
    BaseQuantity, UnitPrice, ExpiryDate, UnitCost, TaxExempt, TaxRate, TaxAmount, LineSubTotal,
    Profit, ProfitBeforeTax, CreatedDate, UpdatedDate
)
SELECT di.InvoiceId, NULL, lp.ProductId, lp.ProductUnitId, lp.Quantity, 0, 0, NULL, NULL, NULL, NULL,
    lp.QuantityPerUnit, lp.Quantity * lp.QuantityPerUnit, lp.UnitPrice, DATEADD(YEAR, 2, SYSUTCDATETIME()),
    lp.UnitCost, lp.TaxExempt, lp.TaxRate, lp.Quantity * lp.UnitPrice * lp.TaxRate / 100,
    lp.Quantity * lp.UnitPrice, lp.Quantity * (lp.UnitPrice - lp.UnitCost), lp.Quantity * (lp.UnitPrice - lp.UnitCost),
    SYSUTCDATETIME(), SYSUTCDATETIME()
FROM #LinePlan AS lp INNER JOIN #DemoInvoices AS di ON di.InvoiceOrdinal = lp.InvoiceOrdinal;

INSERT INTO dbo.InvoicePayments (InvoiceId, PaymentType, Amount, CreatedDate, UpdatedDate)
SELECT di.InvoiceId, ip.PaymentType, i.TotalAmount, i.CreatedDate, i.UpdatedDate
FROM #DemoInvoices AS di
INNER JOIN #InvoicePlan AS ip ON ip.InvoiceOrdinal = di.InvoiceOrdinal
INNER JOIN dbo.Invoice AS i ON i.Id = di.InvoiceId;

IF (SELECT COUNT(*) FROM #DemoSessions) <> 100 THROW 51003, 'Demo shift count validation failed.', 1;
IF (SELECT COUNT(*) FROM #DemoInvoices) <> 10000 THROW 51004, 'Demo invoice count validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.InvoiceLine il INNER JOIN #DemoInvoices di ON di.InvoiceId = il.InvoiceId) <> 30000 THROW 51005, 'Demo line count validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.InvoicePayments p INNER JOIN #DemoInvoices di ON di.InvoiceId = p.InvoiceId) <> 10000 THROW 51006, 'Demo payment count validation failed.', 1;

COMMIT TRANSACTION;

SELECT
    (SELECT COUNT(*) FROM dbo.CashierSession WHERE SessionNumber LIKE N'DEMO-SHIFT-%') AS DemoShifts,
    (SELECT COUNT(*) FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-%') AS DemoInvoices,
    (SELECT COUNT(*) FROM dbo.InvoiceLine il INNER JOIN dbo.Invoice i ON i.Id = il.InvoiceId WHERE i.InvoiceNumber LIKE N'DEMO-%') AS DemoLines,
    (SELECT COUNT(*) FROM dbo.InvoicePayments p INNER JOIN dbo.Invoice i ON i.Id = p.InvoiceId WHERE i.InvoiceNumber LIKE N'DEMO-%') AS DemoPayments;
