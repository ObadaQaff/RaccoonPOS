/*
  Large Spider Pharmacy performance/demo seed.
  Marker: LARGE-DEMO-*
  Scope: inserts demo catalog, parties, purchase stock, links existing demo sales,
         credit balances, invoice payments, stock transactions, and purchase journals.
  This script is intentionally idempotence-protected and must only run on a test DB.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM dbo.Product WHERE Name LIKE N'LARGE-DEMO-PRODUCT-%')
    THROW 51200, 'Large demo catalog already exists. No rows were changed.', 1;
IF EXISTS (SELECT 1 FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-SUPPLIER-%')
    THROW 51201, 'Large demo suppliers already exist. No rows were changed.', 1;
IF EXISTS (SELECT 1 FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%')
    THROW 51202, 'Large demo customers already exist. No rows were changed.', 1;
IF EXISTS (SELECT 1 FROM dbo.Invoice WHERE InvoiceNumber LIKE N'LARGE-DEMO-%')
    THROW 51203, 'Large demo invoices already exist. No rows were changed.', 1;

DECLARE @now datetime2 = SYSDATETIME();
DECLARE @createdBy int = (SELECT TOP (1) Id FROM dbo.[User] WHERE Role IN (0, 1, 4) ORDER BY Id);
DECLARE @subCategoryId int = (SELECT TOP (1) Id FROM dbo.SubCategory ORDER BY Id);
DECLARE @unitId int = (SELECT TOP (1) Id FROM dbo.Unit ORDER BY Id);
DECLARE @fiscalYearId int = (SELECT TOP (1) Id FROM dbo.FiscalYears ORDER BY Id DESC);
DECLARE @accountingPeriodId int = (SELECT TOP (1) Id FROM dbo.AccountingPeriods ORDER BY Id DESC);
DECLARE @inventoryAccountId int = 15;
DECLARE @taxAccountId int = 16;
DECLARE @payableAccountId int = 19;

IF @createdBy IS NULL THROW 51204, 'A system user is required.', 1;
IF @subCategoryId IS NULL OR @unitId IS NULL THROW 51205, 'An existing subcategory and unit are required.', 1;
IF @fiscalYearId IS NULL OR @accountingPeriodId IS NULL THROW 51206, 'An accounting fiscal year and period are required.', 1;
IF (SELECT COUNT(*) FROM dbo.Accounts WHERE Id IN (@inventoryAccountId, @taxAccountId, @payableAccountId)) <> 3
    THROW 51207, 'Required demo posting accounts 15, 16, and 19 were not found.', 1;

CREATE TABLE #DemoSuppliers (RowNumber int NOT NULL PRIMARY KEY, UserId int NOT NULL);
CREATE TABLE #DemoCustomers (RowNumber int NOT NULL PRIMARY KEY, UserId int NOT NULL);
CREATE TABLE #DemoProducts
(
    RowNumber int NOT NULL PRIMARY KEY,
    ProductId int NOT NULL,
    ProductUnitId int NOT NULL,
    SalePrice decimal(18,6) NOT NULL,
    PurchasePrice decimal(18,6) NOT NULL,
    QuantityPerUnit decimal(18,6) NOT NULL,
    TaxRate decimal(18,6) NOT NULL,
    TaxExempt bit NOT NULL
);
CREATE TABLE #PurchaseInvoices
(
    PurchaseOrdinal int NOT NULL PRIMARY KEY,
    InvoiceId int NOT NULL,
    SupplierId int NOT NULL,
    PaymentType int NOT NULL
);
CREATE TABLE #DemoLots
(
    ProductId int NOT NULL PRIMARY KEY,
    ProductUnitId int NOT NULL,
    StockLotId int NOT NULL
);

;WITH Numbers AS
(
    SELECT TOP (400) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT dbo.[User]
(
    Name, PhoneNumber, Password, Role, CreditLimit, CreditDays, OpeningBalance,
    CurrentBalance, CreditStatus, CreatedDate, UpdatedDate
)
SELECT CONCAT(N'LARGE-DEMO-SUPPLIER-', RIGHT(CONCAT(N'0000', N), 4)),
    CONCAT(N'079900', RIGHT(CONCAT(N'0000', N), 4)), N'DemoOnly', 3,
    CONVERT(decimal(18,6), 100000), 30, 0, 0, 1, @now, @now
FROM Numbers;

INSERT #DemoSuppliers (RowNumber, UserId)
SELECT CONVERT(int, RIGHT(Name, 4)), Id
FROM dbo.[User]
WHERE Name LIKE N'LARGE-DEMO-SUPPLIER-%';

;WITH Numbers AS
(
    SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT dbo.[User]
(
    Name, PhoneNumber, Password, Role, CreditLimit, CreditDays, OpeningBalance,
    CurrentBalance, CreditStatus, CreatedDate, UpdatedDate
)
SELECT CONCAT(N'LARGE-DEMO-CUSTOMER-', RIGHT(CONCAT(N'0000', N), 4)),
    CONCAT(N'078800', RIGHT(CONCAT(N'0000', N), 4)), N'DemoOnly', 2,
    CONVERT(decimal(18,6), 5000), 30, 0, 0, 1, @now, @now
FROM Numbers;

INSERT #DemoCustomers (RowNumber, UserId)
SELECT CONVERT(int, RIGHT(Name, 4)), Id
FROM dbo.[User]
WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%';

;WITH Numbers AS
(
    SELECT TOP (10000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT dbo.Product
(
    Name, ITEMCODE, ImageUrl, Description, Status, TaxExempt, TaxRate, MiniQuantity,
    IsSoldOut, SupplierId, SubCategoryId, IsDeleted, CreatedDate, UpdatedDate
)
SELECT CONCAT(N'LARGE-DEMO-PRODUCT-', RIGHT(CONCAT(N'00000', N), 5)),
    CONVERT(bigint, 9900000000000 + N), NULL, N'Generated performance-test product', 1,
    CASE WHEN N % 10 = 0 THEN 1 ELSE 0 END,
    CASE WHEN N % 10 = 0 THEN 0 ELSE 16 END,
    5, 0,
    s.UserId, @subCategoryId, 0, @now, @now
FROM Numbers n
INNER JOIN #DemoSuppliers s ON s.RowNumber = ((n.N - 1) % 400) + 1;

INSERT dbo.ProductUnit
(
    AlternateBarcode, SalePrice, UnTaxedPrice, PurchasePrice, QuantityPerUnit,
    AllowFractionalSale, FractionalPartsPerUnit, FractionalPartName,
    FractionalSalePrice, FractionalSaleCost, IsBaseUnit, IsDefaultSaleUnit,
    IsDefaultPurchaseUnit, ProductId, UnitId, CreatedDate, UpdatedDate
)
SELECT CONCAT(N'LD', RIGHT(CONCAT(N'000000000000', p.ITEMCODE), 12)),
    CONVERT(decimal(18,6), 8 + (p.ITEMCODE % 500) / 10.0),
    CONVERT(decimal(18,6), 8 + (p.ITEMCODE % 500) / 10.0),
    CONVERT(decimal(18,6), 4 + (p.ITEMCODE % 250) / 10.0),
    1, 0, 1, NULL, NULL, NULL, 1, 1, 1, p.Id, @unitId, @now, @now
FROM dbo.Product p
WHERE p.Name LIKE N'LARGE-DEMO-PRODUCT-%';

INSERT #DemoProducts
(
    RowNumber, ProductId, ProductUnitId, SalePrice, PurchasePrice,
    QuantityPerUnit, TaxRate, TaxExempt
)
SELECT CONVERT(int, RIGHT(p.Name, 5)), p.Id, pu.Id, pu.SalePrice, pu.PurchasePrice,
    CASE WHEN pu.QuantityPerUnit <= 0 THEN 1 ELSE pu.QuantityPerUnit END,
    COALESCE(p.TaxRate, 0), COALESCE(p.TaxExempt, 0)
FROM dbo.Product p
INNER JOIN dbo.ProductUnit pu ON pu.ProductId = p.Id
WHERE p.Name LIKE N'LARGE-DEMO-PRODUCT-%';

;WITH Numbers AS
(
    SELECT TOP (400) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT dbo.Invoice
(
    InvoiceNumber, InvoiceType, PaymentType, CasherId, SupplierId, CustomerId,
    IsInsuranceSale, PatientResponsibility, InsuranceResponsibility, UserId,
    ExchangeRate, DocumentDate, DueDate, ReferenceNumber, PostingStatus,
    CreatedBy, UpdatedBy, TotalAmount, Notes, Status, IsPOS, OpenedAt, ClosedAt,
    DiscountAmount, SubTotal, TotalTax, TotalCOGS, GrossProfit, NetSales,
    JordanEInvoiceStatus, JordanEInvoiceAttemptCount, CreatedDate, UpdatedDate,
    CostPriceIncludesTax
)
SELECT CONCAT(N'LARGE-DEMO-PUR-', RIGHT(CONCAT(N'0000', n.N), 4)), 2,
    CASE WHEN n.N % 3 = 0 THEN 2 ELSE 1 END, NULL, s.UserId, NULL, 0, 0, 0,
    @createdBy, 1, DATEADD(DAY, -n.N, @now), DATEADD(DAY, 30 - n.N, @now),
    CONCAT(N'LARGE-DEMO-PUR-', RIGHT(CONCAT(N'0000', n.N), 4)), 1,
    @createdBy, @createdBy, totals.TotalAmount, N'LARGE-DEMO purchase invoice',
    2, 0, DATEADD(DAY, -n.N, @now), DATEADD(DAY, -n.N, @now), 0,
    totals.SubTotal, totals.TotalTax, totals.TotalCOGS, 0, 0, 0, 0,
    DATEADD(DAY, -n.N, @now), DATEADD(DAY, -n.N, @now), 1
FROM Numbers n
INNER JOIN #DemoSuppliers s ON s.RowNumber = n.N
CROSS APPLY
(
    SELECT SUM(p.PurchasePrice * 100) AS SubTotal,
        SUM(p.PurchasePrice * 100 * p.TaxRate / 100) AS TotalTax,
        SUM(p.PurchasePrice * 100) AS TotalCOGS,
        SUM(p.PurchasePrice * 100 * (1 + p.TaxRate / 100)) AS TotalAmount
    FROM #DemoProducts p
    WHERE p.RowNumber BETWEEN ((n.N - 1) * 25) + 1 AND n.N * 25
) totals;

INSERT #PurchaseInvoices (PurchaseOrdinal, InvoiceId, SupplierId, PaymentType)
SELECT CONVERT(int, RIGHT(i.InvoiceNumber, 4)), i.Id, i.SupplierId, i.PaymentType
FROM dbo.Invoice i
WHERE i.InvoiceNumber LIKE N'LARGE-DEMO-PUR-%';

INSERT dbo.InvoiceLine
(
    InvoiceId, ProductId, ProductUnitId, Quantity, LineDiscountAmount, FreeQuantity,
    QuantityPerUnitSnapshot, BaseQuantity, UnitPrice, ExpiryDate, UnitCost,
    TaxExempt, TaxRate, TaxAmount, LineSubTotal, Profit, ProfitBeforeTax,
    CreatedDate, UpdatedDate
)
SELECT pi.InvoiceId, p.ProductId, p.ProductUnitId, 100, 0, 0, p.QuantityPerUnit,
    100 * p.QuantityPerUnit, p.PurchasePrice, DATEADD(YEAR, 2, @now), p.PurchasePrice,
    p.TaxExempt, p.TaxRate, 100 * p.PurchasePrice * p.TaxRate / 100,
    100 * p.PurchasePrice, 0, 0, @now, @now
FROM #PurchaseInvoices pi
INNER JOIN #DemoProducts p ON p.RowNumber BETWEEN ((pi.PurchaseOrdinal - 1) * 25) + 1 AND pi.PurchaseOrdinal * 25;

INSERT dbo.InvoicePayments (InvoiceId, PaymentType, Amount, CreatedDate, UpdatedDate)
SELECT i.Id, i.PaymentType, i.TotalAmount, @now, @now
FROM dbo.Invoice i
WHERE i.InvoiceNumber LIKE N'LARGE-DEMO-PUR-%';

INSERT dbo.StockLot
(
    ProductId, ProductUnitId, Quantity, RemainingQuantity, QuantityPerUnitSnapshot,
    BaseQuantity, RemainingBaseQuantity, PurchasePrice, PurchaseAcquisitionCost,
    SourcePurchaseLineId, SalePrice, ExpiryDate, Notes, Status, CreatedDate, UpdatedDate
)
SELECT p.ProductId, p.ProductUnitId, 100, 100, p.QuantityPerUnit, 100 * p.QuantityPerUnit,
    100 * p.QuantityPerUnit, p.PurchasePrice, p.PurchasePrice * 100, il.Id, p.SalePrice,
    DATEADD(YEAR, 2, @now), N'LARGE-DEMO purchase stock', 1, @now, @now
FROM #DemoProducts p
INNER JOIN dbo.InvoiceLine il ON il.ProductId = p.ProductId AND il.ProductUnitId = p.ProductUnitId
INNER JOIN dbo.Invoice i ON i.Id = il.InvoiceId AND i.InvoiceNumber LIKE N'LARGE-DEMO-PUR-%';

INSERT #DemoLots (ProductId, ProductUnitId, StockLotId)
SELECT ProductId, ProductUnitId, Id
FROM dbo.StockLot
WHERE Notes = N'LARGE-DEMO purchase stock';

INSERT dbo.Stock
(
    WarehouseId, ProductId, ProductUnitId, Quantity, PurchasePrice, SalePrice,
    LastMovementDate, CreatedDate, UpdatedDate
)
SELECT NULL, p.ProductId, p.ProductUnitId, 100, p.PurchasePrice, p.SalePrice,
    @now, @now, @now
FROM #DemoProducts p;

INSERT dbo.StockTransaction
(
    ProductId, ProductUnitId, StockId, WarehouseId, StockLotId, StockAdjustmentId,
    StockDocumentId, Quantity, QuantityPerUnitSnapshot, BaseQuantity, UnitPrice,
    ExpiryDate, TransactionType, InvoiceId, VoucherId, CasherId, CashierSessionId,
    CustomerId, BranchId, TransactionDate, Notes, ReferenceNumber, SourceType,
    SourceId, CreatedBy, CreatedDate, UpdatedDate
)
SELECT p.ProductId, p.ProductUnitId, s.Id, NULL, l.StockLotId, NULL, NULL, 100,
    p.QuantityPerUnit, 100 * p.QuantityPerUnit, p.PurchasePrice, DATEADD(YEAR, 2, @now),
    1, il.InvoiceId, NULL, NULL, NULL, NULL, NULL, i.CreatedDate,
    N'LARGE-DEMO purchase inbound', i.InvoiceNumber, 2, i.Id, @createdBy, @now, @now
FROM #DemoProducts p
INNER JOIN #DemoLots l ON l.ProductId = p.ProductId AND l.ProductUnitId = p.ProductUnitId
INNER JOIN dbo.Stock s ON s.ProductId = p.ProductId AND s.ProductUnitId = p.ProductUnitId AND s.WarehouseId IS NULL
INNER JOIN dbo.InvoiceLine il ON il.ProductId = p.ProductId AND il.ProductUnitId = p.ProductUnitId
INNER JOIN dbo.Invoice i ON i.Id = il.InvoiceId AND i.InvoiceNumber LIKE N'LARGE-DEMO-PUR-%';

;WITH ExistingSales AS
(
    SELECT i.Id, ROW_NUMBER() OVER (ORDER BY i.Id) AS RowNumber
    FROM dbo.Invoice i
    WHERE i.InvoiceNumber LIKE N'DEMO-INV-%' AND i.InvoiceType = 0 AND i.CustomerId IS NULL
)
UPDATE i
SET CustomerId = c.UserId,
    DueDate = CASE WHEN i.PaymentType = 2 THEN DATEADD(DAY, 30, COALESCE(i.DocumentDate, @now)) ELSE i.DueDate END
FROM dbo.Invoice i
INNER JOIN ExistingSales s ON s.Id = i.Id
INNER JOIN #DemoCustomers c ON c.RowNumber = ((s.RowNumber - 1) % 1000) + 1;

UPDATE i
SET SupplierId = s.UserId
FROM dbo.Invoice i
INNER JOIN
(
    SELECT Id, ROW_NUMBER() OVER (ORDER BY Id) AS RowNumber
    FROM dbo.Invoice
    WHERE InvoiceNumber LIKE N'DEMO-PUR-%' AND SupplierId IS NULL
) x ON x.Id = i.Id
INNER JOIN #DemoSuppliers s ON s.RowNumber = ((x.RowNumber - 1) % 400) + 1;

UPDATE u
SET CurrentBalance = COALESCE(x.Amount, 0), UpdatedDate = @now
FROM dbo.[User] u
LEFT JOIN
(
    SELECT SupplierId AS UserId, SUM(CASE WHEN PaymentType = 2 THEN TotalAmount ELSE 0 END) AS Amount
    FROM dbo.Invoice
    WHERE SupplierId IS NOT NULL AND (InvoiceNumber LIKE N'LARGE-DEMO-PUR-%' OR InvoiceNumber LIKE N'DEMO-PUR-%')
    GROUP BY SupplierId
) x ON x.UserId = u.Id
WHERE u.Name LIKE N'LARGE-DEMO-SUPPLIER-%';

UPDATE u
SET CurrentBalance = COALESCE(x.Amount, 0), UpdatedDate = @now
FROM dbo.[User] u
LEFT JOIN
(
    SELECT CustomerId AS UserId, SUM(CASE WHEN PaymentType = 2 THEN TotalAmount ELSE 0 END) AS Amount
    FROM dbo.Invoice
    WHERE CustomerId IS NOT NULL AND InvoiceNumber LIKE N'DEMO-INV-%'
    GROUP BY CustomerId
) x ON x.UserId = u.Id
WHERE u.Name LIKE N'LARGE-DEMO-CUSTOMER-%';

INSERT dbo.JournalEntries
(
    EntryNumber, EntryDate, Description, Status, IsDraft, SourceType, SourceId,
    ReferenceType, ReferenceId, ReferenceNumber, Notes, FiscalYearId,
    AccountingPeriodId, BranchId, WarehouseId, CashierSessionId, CurrencyId,
    CreatedBy, UpdatedBy, ApprovedBy, ApprovedAt, CreatedDate, UpdatedDate
)
SELECT CONCAT(N'LARGE-DEMO-JE-PUR-', RIGHT(CONCAT(N'0000', i.PurchaseOrdinal), 4)),
    dboInvoice.CreatedDate, N'Large demo purchase posting', 2, 0, 2, dboInvoice.Id,
    N'Invoice', dboInvoice.Id, dboInvoice.InvoiceNumber, N'LARGE-DEMO DATA',
    @fiscalYearId, @accountingPeriodId, NULL, NULL, NULL, NULL, @createdBy,
    @createdBy, @createdBy, dboInvoice.CreatedDate, @now, @now
FROM #PurchaseInvoices i
INNER JOIN dbo.Invoice dboInvoice ON dboInvoice.Id = i.InvoiceId

INSERT dbo.JournalEntryLines
(
    JournalEntryId, AccountId, LineNumber, Debit, Credit, Description,
    SupplierId, InvoiceId, ReferenceType, ReferenceId, CreatedDate, UpdatedDate
)
SELECT je.Id, x.AccountId, x.LineNumber, x.Debit, x.Credit, N'LARGE-DEMO purchase posting',
    inv.SupplierId, inv.InvoiceId, N'Invoice', inv.InvoiceId, @now, @now
FROM dbo.JournalEntries je
INNER JOIN #PurchaseInvoices inv ON je.SourceId = inv.InvoiceId
CROSS APPLY
(
    SELECT @inventoryAccountId AS AccountId, 1 AS LineNumber, invInvoice.SubTotal AS Debit, CONVERT(decimal(18,6), 0) AS Credit
    FROM dbo.Invoice invInvoice WHERE invInvoice.Id = inv.InvoiceId
    UNION ALL
    SELECT @taxAccountId, 2, invInvoice.TotalTax, 0 FROM dbo.Invoice invInvoice WHERE invInvoice.Id = inv.InvoiceId
    UNION ALL
    SELECT @payableAccountId, 3, 0, invInvoice.TotalAmount FROM dbo.Invoice invInvoice WHERE invInvoice.Id = inv.InvoiceId
) x
WHERE je.EntryNumber LIKE N'LARGE-DEMO-JE-PUR-%';

UPDATE dbo.Invoice
SET PostingStatus = 3
WHERE InvoiceNumber LIKE N'LARGE-DEMO-PUR-%';

IF (SELECT COUNT(*) FROM #DemoSuppliers) <> 400 THROW 51208, 'Supplier count validation failed.', 1;
IF (SELECT COUNT(*) FROM #DemoCustomers) <> 1000 THROW 51209, 'Customer count validation failed.', 1;
IF (SELECT COUNT(*) FROM #DemoProducts) <> 10000 THROW 51210, 'Product count validation failed.', 1;
IF (SELECT COUNT(*) FROM #PurchaseInvoices) <> 400 THROW 51211, 'Purchase invoice count validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.InvoiceLine il INNER JOIN dbo.Invoice i ON i.Id = il.InvoiceId WHERE i.InvoiceNumber LIKE N'LARGE-DEMO-PUR-%') <> 10000 THROW 51212, 'Purchase line count validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.StockLot WHERE Notes = N'LARGE-DEMO purchase stock') <> 10000 THROW 51213, 'Stock lot count validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.StockTransaction WHERE ReferenceNumber LIKE N'LARGE-DEMO-PUR-%') <> 10000 THROW 51214, 'Stock transaction count validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.JournalEntries WHERE EntryNumber LIKE N'LARGE-DEMO-JE-PUR-%') <> 400 THROW 51215, 'Journal entry count validation failed.', 1;
IF EXISTS
(
    SELECT 1
    FROM dbo.JournalEntries je
    WHERE je.EntryNumber LIKE N'LARGE-DEMO-JE-PUR-%'
      AND ABS(COALESCE((SELECT SUM(Debit - Credit) FROM dbo.JournalEntryLines jl WHERE jl.JournalEntryId = je.Id), 0)) > 0.01
)
    THROW 51216, 'A large demo purchase journal entry is not balanced.', 1;

COMMIT TRANSACTION;

SELECT
    (SELECT COUNT(*) FROM dbo.Product WHERE Name LIKE N'LARGE-DEMO-PRODUCT-%') AS DemoProducts,
    (SELECT COUNT(*) FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-SUPPLIER-%') AS DemoSuppliers,
    (SELECT COUNT(*) FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%') AS DemoCustomers,
    (SELECT COUNT(*) FROM dbo.Invoice WHERE InvoiceNumber LIKE N'LARGE-DEMO-PUR-%') AS DemoPurchaseInvoices,
    (SELECT COUNT(*) FROM dbo.InvoiceLine il INNER JOIN dbo.Invoice i ON i.Id = il.InvoiceId WHERE i.InvoiceNumber LIKE N'LARGE-DEMO-PUR-%') AS DemoPurchaseLines,
    (SELECT COUNT(*) FROM dbo.StockLot WHERE Notes = N'LARGE-DEMO purchase stock') AS DemoStockLots,
    (SELECT COUNT(*) FROM dbo.StockTransaction WHERE ReferenceNumber LIKE N'LARGE-DEMO-PUR-%') AS DemoStockTransactions,
    (SELECT COUNT(*) FROM dbo.JournalEntries WHERE EntryNumber LIKE N'LARGE-DEMO-JE-PUR-%') AS DemoPurchaseJournals,
    (SELECT COUNT(*) FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-INV-%' AND CustomerId IS NOT NULL) AS LinkedDemoSales;
