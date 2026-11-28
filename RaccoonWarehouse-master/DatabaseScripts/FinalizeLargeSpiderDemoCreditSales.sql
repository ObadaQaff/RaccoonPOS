/* Completes customer-credit coverage for the large Spider Pharmacy demo seed. */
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

IF EXISTS
(
    SELECT 1
    FROM dbo.Invoice i
    WHERE i.InvoiceNumber LIKE N'DEMO-INV-%'
      AND i.CustomerId IN (SELECT Id FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%')
      AND i.PaymentType = 2
)
    THROW 51220, 'Large demo customer credit sales are already finalized.', 1;

;WITH SalesToCredit AS
(
    SELECT i.Id, ROW_NUMBER() OVER (ORDER BY i.Id) AS RowNumber
    FROM dbo.Invoice i
    WHERE i.InvoiceNumber LIKE N'DEMO-INV-%'
      AND i.CustomerId IN (SELECT Id FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%')
)
UPDATE i
SET PaymentType = 2,
    DueDate = DATEADD(DAY, 30, COALESCE(i.DocumentDate, SYSDATETIME()))
FROM dbo.Invoice i
INNER JOIN SalesToCredit s ON s.Id = i.Id
WHERE s.RowNumber % 4 = 0;

UPDATE p
SET PaymentType = 2,
    UpdatedDate = SYSDATETIME()
FROM dbo.InvoicePayments p
INNER JOIN dbo.Invoice i ON i.Id = p.InvoiceId
WHERE i.InvoiceNumber LIKE N'DEMO-INV-%'
  AND i.CustomerId IN (SELECT Id FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%')
  AND i.PaymentType = 2;

UPDATE u
SET CurrentBalance = COALESCE(x.Amount, 0),
    UpdatedDate = SYSDATETIME()
FROM dbo.[User] u
LEFT JOIN
(
    SELECT CustomerId AS UserId,
        SUM(CASE WHEN PaymentType = 2 THEN TotalAmount ELSE 0 END) AS Amount
    FROM dbo.Invoice
    WHERE InvoiceNumber LIKE N'DEMO-INV-%'
      AND CustomerId IS NOT NULL
    GROUP BY CustomerId
) x ON x.UserId = u.Id
WHERE u.Name LIKE N'LARGE-DEMO-CUSTOMER-%';

IF (SELECT COUNT(*) FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-INV-%' AND CustomerId IS NOT NULL AND PaymentType = 2) < 2000
    THROW 51221, 'Customer credit invoice validation failed.', 1;
IF (SELECT COUNT(*) FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%' AND CurrentBalance > 0) = 0
    THROW 51222, 'Customer credit balance validation failed.', 1;

COMMIT TRANSACTION;

SELECT
    (SELECT COUNT(*) FROM dbo.Invoice WHERE InvoiceNumber LIKE N'DEMO-INV-%' AND CustomerId IS NOT NULL AND PaymentType = 2) AS CreditSales,
    (SELECT COUNT(*) FROM dbo.[User] WHERE Name LIKE N'LARGE-DEMO-CUSTOMER-%' AND CurrentBalance > 0) AS CustomersWithCredit;
