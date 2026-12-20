/*
    Delegates phases 1–5 — field orders (pre-sale + van sale), delivery, collections, custody
    settlement, visits/routes, returns, van stock, commission plans and monthly targets.
    Apply manually to the POS database after taking a backup.
    Run DELEGATES_PHASE0_DATABASE_UPDATE.sql FIRST. SQL Server compatible and safe to run more than once.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.[Delegate]', N'U') IS NULL       THROW 52000, 'dbo.Delegate does not exist. Stop and verify the database.', 1;
IF OBJECT_ID(N'dbo.DelegateCustomers', N'U') IS NULL THROW 52001, 'Run DELEGATES_PHASE0_DATABASE_UPDATE.sql first.', 1;
IF OBJECT_ID(N'dbo.[User]', N'U') IS NULL           THROW 52002, 'dbo.User does not exist.', 1;
IF OBJECT_ID(N'dbo.Product', N'U') IS NULL          THROW 52003, 'dbo.Product does not exist.', 1;
IF OBJECT_ID(N'dbo.ProductUnit', N'U') IS NULL      THROW 52004, 'dbo.ProductUnit does not exist.', 1;
IF OBJECT_ID(N'dbo.Invoice', N'U') IS NULL          THROW 52005, 'dbo.Invoice does not exist.', 1;
IF OBJECT_ID(N'dbo.Voucher', N'U') IS NULL          THROW 52006, 'dbo.Voucher does not exist.', 1;
IF OBJECT_ID(N'dbo.Warehouse', N'U') IS NULL        THROW 52007, 'dbo.Warehouse does not exist.', 1;

/* 1) Field orders (phase 1) — Mode 1 = pre-sale, 2 = van sale */
IF OBJECT_ID(N'dbo.DelegateOrders', N'U') IS NULL
    CREATE TABLE dbo.DelegateOrders
    (
        Id                    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateOrders PRIMARY KEY,
        EventId               uniqueidentifier NOT NULL,
        DelegateId            int NOT NULL CONSTRAINT FK_DelegateOrders_Delegate FOREIGN KEY REFERENCES dbo.[Delegate](Id),
        CustomerId            int NOT NULL CONSTRAINT FK_DelegateOrders_User FOREIGN KEY REFERENCES dbo.[User](Id),
        Mode                  int NOT NULL,
        Status                int NOT NULL,
        IsCash                bit NOT NULL CONSTRAINT DF_DelegateOrders_IsCash DEFAULT (0),
        DiscountPercent       decimal(18,6) NOT NULL CONSTRAINT DF_DelegateOrders_DiscountPercent DEFAULT (0),
        EstimatedTotal        decimal(18,6) NOT NULL CONSTRAINT DF_DelegateOrders_EstimatedTotal DEFAULT (0),
        Notes                 nvarchar(1000) NULL,
        RequestedDate         date NULL,
        AssignedDistributorId int NULL CONSTRAINT FK_DelegateOrders_Distributor FOREIGN KEY REFERENCES dbo.[Delegate](Id),
        InvoiceId             int NULL CONSTRAINT FK_DelegateOrders_Invoice FOREIGN KEY REFERENCES dbo.Invoice(Id),
        DecisionNote          nvarchar(500) NULL,
        DecidedByUserId       int NULL,
        DecidedAt             datetime2 NULL,
        DeliveredAt           datetime2 NULL,
        DeliveryNote          nvarchar(500) NULL,
        Latitude              decimal(9,6) NULL,
        Longitude             decimal(9,6) NULL,
        CreatedDate           datetime2 NOT NULL,
        UpdatedDate           datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DelegateOrders_EventId' AND object_id = OBJECT_ID(N'dbo.DelegateOrders'))
    CREATE UNIQUE INDEX UX_DelegateOrders_EventId ON dbo.DelegateOrders (EventId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateOrders_Status' AND object_id = OBJECT_ID(N'dbo.DelegateOrders'))
    CREATE INDEX IX_DelegateOrders_Status ON dbo.DelegateOrders (Status, CreatedDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateOrders_DelegateId' AND object_id = OBJECT_ID(N'dbo.DelegateOrders'))
    CREATE INDEX IX_DelegateOrders_DelegateId ON dbo.DelegateOrders (DelegateId, CreatedDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateOrders_AssignedDistributorId' AND object_id = OBJECT_ID(N'dbo.DelegateOrders'))
    CREATE INDEX IX_DelegateOrders_AssignedDistributorId ON dbo.DelegateOrders (AssignedDistributorId, Status);

IF OBJECT_ID(N'dbo.DelegateOrderLines', N'U') IS NULL
    CREATE TABLE dbo.DelegateOrderLines
    (
        Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateOrderLines PRIMARY KEY,
        OrderId       int NOT NULL CONSTRAINT FK_DelegateOrderLines_Order FOREIGN KEY REFERENCES dbo.DelegateOrders(Id) ON DELETE CASCADE,
        ProductId     int NOT NULL CONSTRAINT FK_DelegateOrderLines_Product FOREIGN KEY REFERENCES dbo.Product(Id),
        ProductUnitId int NOT NULL CONSTRAINT FK_DelegateOrderLines_ProductUnit FOREIGN KEY REFERENCES dbo.ProductUnit(Id),
        Quantity      decimal(18,6) NOT NULL,
        UnitPrice     decimal(18,6) NOT NULL,
        CreatedDate   datetime2 NOT NULL,
        UpdatedDate   datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateOrderLines_OrderId' AND object_id = OBJECT_ID(N'dbo.DelegateOrderLines'))
    CREATE INDEX IX_DelegateOrderLines_OrderId ON dbo.DelegateOrderLines (OrderId);

/* 2) Collections and custody settlements (phase 2) — Method 1 = cash, 2 = check */
IF OBJECT_ID(N'dbo.DelegateSettlements', N'U') IS NULL
    CREATE TABLE dbo.DelegateSettlements
    (
        Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateSettlements PRIMARY KEY,
        DelegateId      int NOT NULL CONSTRAINT FK_DelegateSettlements_Delegate FOREIGN KEY REFERENCES dbo.[Delegate](Id),
        SettlementDate  date NOT NULL,
        Status          int NOT NULL,
        ExpectedCash    decimal(18,6) NOT NULL CONSTRAINT DF_DelegateSettlements_ExpectedCash DEFAULT (0),
        ExpectedChecks  decimal(18,6) NOT NULL CONSTRAINT DF_DelegateSettlements_ExpectedChecks DEFAULT (0),
        CountedCash     decimal(18,6) NULL,
        Difference      decimal(18,6) NULL,
        RepNote         nvarchar(500) NULL,
        OfficeNote      nvarchar(500) NULL,
        ClosedByUserId  int NULL,
        ClosedAt        datetime2 NULL,
        CreatedDate     datetime2 NOT NULL,
        UpdatedDate     datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateSettlements_DelegateId' AND object_id = OBJECT_ID(N'dbo.DelegateSettlements'))
    CREATE INDEX IX_DelegateSettlements_DelegateId ON dbo.DelegateSettlements (DelegateId, SettlementDate);

IF OBJECT_ID(N'dbo.DelegateCollections', N'U') IS NULL
    CREATE TABLE dbo.DelegateCollections
    (
        Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateCollections PRIMARY KEY,
        EventId         uniqueidentifier NOT NULL,
        DelegateId      int NOT NULL CONSTRAINT FK_DelegateCollections_Delegate FOREIGN KEY REFERENCES dbo.[Delegate](Id),
        CustomerId      int NOT NULL CONSTRAINT FK_DelegateCollections_User FOREIGN KEY REFERENCES dbo.[User](Id),
        Amount          decimal(18,6) NOT NULL,
        Method          int NOT NULL,
        CheckNumber     nvarchar(50) NULL,
        CheckBank       nvarchar(100) NULL,
        CheckDueDate    date NULL,
        OrderId         int NULL CONSTRAINT FK_DelegateCollections_Order FOREIGN KEY REFERENCES dbo.DelegateOrders(Id),
        Notes           nvarchar(500) NULL,
        Status          int NOT NULL,
        VoucherId       int NULL CONSTRAINT FK_DelegateCollections_Voucher FOREIGN KEY REFERENCES dbo.Voucher(Id),
        SettlementId    int NULL CONSTRAINT FK_DelegateCollections_Settlement FOREIGN KEY REFERENCES dbo.DelegateSettlements(Id),
        DecisionNote    nvarchar(500) NULL,
        DecidedByUserId int NULL,
        DecidedAt       datetime2 NULL,
        Latitude        decimal(9,6) NULL,
        Longitude       decimal(9,6) NULL,
        CreatedDate     datetime2 NOT NULL,
        UpdatedDate     datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DelegateCollections_EventId' AND object_id = OBJECT_ID(N'dbo.DelegateCollections'))
    CREATE UNIQUE INDEX UX_DelegateCollections_EventId ON dbo.DelegateCollections (EventId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateCollections_DelegateId' AND object_id = OBJECT_ID(N'dbo.DelegateCollections'))
    CREATE INDEX IX_DelegateCollections_DelegateId ON dbo.DelegateCollections (DelegateId, Status, CreatedDate);

/* 3) Visits and route days (phase 3) — VisitDays bit mask: Sun=1 Mon=2 Tue=4 Wed=8 Thu=16 Fri=32 Sat=64 */
IF COL_LENGTH(N'dbo.DelegateCustomers', N'VisitDays') IS NULL
    ALTER TABLE dbo.DelegateCustomers ADD VisitDays int NOT NULL CONSTRAINT DF_DelegateCustomers_VisitDays DEFAULT (0);
IF COL_LENGTH(N'dbo.DelegateCustomers', N'VisitOrder') IS NULL
    ALTER TABLE dbo.DelegateCustomers ADD VisitOrder int NOT NULL CONSTRAINT DF_DelegateCustomers_VisitOrder DEFAULT (0);

IF OBJECT_ID(N'dbo.DelegateVisits', N'U') IS NULL
    CREATE TABLE dbo.DelegateVisits
    (
        Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateVisits PRIMARY KEY,
        EventId     uniqueidentifier NOT NULL,
        DelegateId  int NOT NULL CONSTRAINT FK_DelegateVisits_Delegate FOREIGN KEY REFERENCES dbo.[Delegate](Id),
        CustomerId  int NOT NULL CONSTRAINT FK_DelegateVisits_User FOREIGN KEY REFERENCES dbo.[User](Id),
        VisitedAt   datetime2 NOT NULL,
        Outcome     int NOT NULL,
        Notes       nvarchar(500) NULL,
        Latitude    decimal(9,6) NULL,
        Longitude   decimal(9,6) NULL,
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DelegateVisits_EventId' AND object_id = OBJECT_ID(N'dbo.DelegateVisits'))
    CREATE UNIQUE INDEX UX_DelegateVisits_EventId ON dbo.DelegateVisits (EventId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateVisits_DelegateId' AND object_id = OBJECT_ID(N'dbo.DelegateVisits'))
    CREATE INDEX IX_DelegateVisits_DelegateId ON dbo.DelegateVisits (DelegateId, VisitedAt);

/* 4) Returns and van stock (phase 4) */
IF OBJECT_ID(N'dbo.DelegateReturns', N'U') IS NULL
    CREATE TABLE dbo.DelegateReturns
    (
        Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateReturns PRIMARY KEY,
        EventId         uniqueidentifier NOT NULL,
        DelegateId      int NOT NULL CONSTRAINT FK_DelegateReturns_Delegate FOREIGN KEY REFERENCES dbo.[Delegate](Id),
        CustomerId      int NOT NULL CONSTRAINT FK_DelegateReturns_User FOREIGN KEY REFERENCES dbo.[User](Id),
        Reason          nvarchar(500) NOT NULL,
        ToVan           bit NOT NULL CONSTRAINT DF_DelegateReturns_ToVan DEFAULT (0),
        Status          int NOT NULL,
        ReturnInvoiceId int NULL CONSTRAINT FK_DelegateReturns_Invoice FOREIGN KEY REFERENCES dbo.Invoice(Id),
        DecisionNote    nvarchar(500) NULL,
        DecidedByUserId int NULL,
        DecidedAt       datetime2 NULL,
        CreatedDate     datetime2 NOT NULL,
        UpdatedDate     datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DelegateReturns_EventId' AND object_id = OBJECT_ID(N'dbo.DelegateReturns'))
    CREATE UNIQUE INDEX UX_DelegateReturns_EventId ON dbo.DelegateReturns (EventId);

IF OBJECT_ID(N'dbo.DelegateReturnLines', N'U') IS NULL
    CREATE TABLE dbo.DelegateReturnLines
    (
        Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateReturnLines PRIMARY KEY,
        ReturnId      int NOT NULL CONSTRAINT FK_DelegateReturnLines_Return FOREIGN KEY REFERENCES dbo.DelegateReturns(Id) ON DELETE CASCADE,
        ProductId     int NOT NULL CONSTRAINT FK_DelegateReturnLines_Product FOREIGN KEY REFERENCES dbo.Product(Id),
        ProductUnitId int NOT NULL CONSTRAINT FK_DelegateReturnLines_ProductUnit FOREIGN KEY REFERENCES dbo.ProductUnit(Id),
        Quantity      decimal(18,6) NOT NULL,
        UnitPrice     decimal(18,6) NOT NULL,
        CreatedDate   datetime2 NOT NULL,
        UpdatedDate   datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateReturnLines_ReturnId' AND object_id = OBJECT_ID(N'dbo.DelegateReturnLines'))
    CREATE INDEX IX_DelegateReturnLines_ReturnId ON dbo.DelegateReturnLines (ReturnId);

/* Van custody ledger, in base units: 1 Load(+) 2 Sale(-) 3 Unload(-) 4 Return(+) 5 Adjustment(+/-) 6 Sale reversal(+) */
IF OBJECT_ID(N'dbo.DelegateVanMovements', N'U') IS NULL
    CREATE TABLE dbo.DelegateVanMovements
    (
        Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateVanMovements PRIMARY KEY,
        VanWarehouseId  int NOT NULL CONSTRAINT FK_DelegateVanMovements_Warehouse FOREIGN KEY REFERENCES dbo.Warehouse(Id),
        DelegateId      int NULL CONSTRAINT FK_DelegateVanMovements_Delegate FOREIGN KEY REFERENCES dbo.[Delegate](Id),
        ProductId       int NOT NULL CONSTRAINT FK_DelegateVanMovements_Product FOREIGN KEY REFERENCES dbo.Product(Id),
        ProductUnitId   int NOT NULL CONSTRAINT FK_DelegateVanMovements_ProductUnit FOREIGN KEY REFERENCES dbo.ProductUnit(Id),
        BaseQuantity    decimal(18,6) NOT NULL,
        MovementType    int NOT NULL,
        ReferenceId     int NULL,
        Notes           nvarchar(500) NULL,
        CreatedByUserId int NULL,
        CreatedDate     datetime2 NOT NULL,
        UpdatedDate     datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateVanMovements_Van' AND object_id = OBJECT_ID(N'dbo.DelegateVanMovements'))
    CREATE INDEX IX_DelegateVanMovements_Van ON dbo.DelegateVanMovements (VanWarehouseId, ProductUnitId) INCLUDE (BaseQuantity);

/* 5) Commission plans and monthly targets (phase 5) — Basis 1 = net sales, 2 = collections */
IF OBJECT_ID(N'dbo.DelegateCommissionPlans', N'U') IS NULL
    CREATE TABLE dbo.DelegateCommissionPlans
    (
        Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateCommissionPlans PRIMARY KEY,
        Name        nvarchar(200) NOT NULL,
        Notes       nvarchar(500) NULL,
        IsActive    bit NOT NULL CONSTRAINT DF_DelegateCommissionPlans_IsActive DEFAULT (1),
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL
    );

IF OBJECT_ID(N'dbo.DelegateCommissionRules', N'U') IS NULL
    CREATE TABLE dbo.DelegateCommissionRules
    (
        Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateCommissionRules PRIMARY KEY,
        PlanId      int NOT NULL CONSTRAINT FK_DelegateCommissionRules_Plan FOREIGN KEY REFERENCES dbo.DelegateCommissionPlans(Id) ON DELETE CASCADE,
        Basis       int NOT NULL,
        RatePercent decimal(18,6) NOT NULL,
        MinAmount   decimal(18,6) NOT NULL CONSTRAINT DF_DelegateCommissionRules_MinAmount DEFAULT (0),
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateCommissionRules_PlanId' AND object_id = OBJECT_ID(N'dbo.DelegateCommissionRules'))
    CREATE INDEX IX_DelegateCommissionRules_PlanId ON dbo.DelegateCommissionRules (PlanId);

IF COL_LENGTH(N'dbo.[Delegate]', N'CommissionPlanId') IS NULL
    ALTER TABLE dbo.[Delegate] ADD CommissionPlanId int NULL;
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Delegate_DelegateCommissionPlans_CommissionPlanId')
    EXEC(N'ALTER TABLE dbo.[Delegate] ADD CONSTRAINT FK_Delegate_DelegateCommissionPlans_CommissionPlanId FOREIGN KEY (CommissionPlanId) REFERENCES dbo.DelegateCommissionPlans(Id);');

IF OBJECT_ID(N'dbo.DelegateTargets', N'U') IS NULL
    CREATE TABLE dbo.DelegateTargets
    (
        Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateTargets PRIMARY KEY,
        DelegateId       int NOT NULL CONSTRAINT FK_DelegateTargets_Delegate FOREIGN KEY REFERENCES dbo.[Delegate](Id) ON DELETE CASCADE,
        [Year]           int NOT NULL,
        [Month]          int NOT NULL,
        SalesTarget      decimal(18,6) NOT NULL CONSTRAINT DF_DelegateTargets_SalesTarget DEFAULT (0),
        CollectionTarget decimal(18,6) NOT NULL CONSTRAINT DF_DelegateTargets_CollectionTarget DEFAULT (0),
        VisitTarget      int NOT NULL CONSTRAINT DF_DelegateTargets_VisitTarget DEFAULT (0),
        CreatedDate      datetime2 NOT NULL,
        UpdatedDate      datetime2 NOT NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DelegateTargets_Period' AND object_id = OBJECT_ID(N'dbo.DelegateTargets'))
    CREATE UNIQUE INDEX UX_DelegateTargets_Period ON dbo.DelegateTargets (DelegateId, [Year], [Month]);

/* 6) Default commission plan (only when there are none) */
IF NOT EXISTS (SELECT 1 FROM dbo.DelegateCommissionPlans)
BEGIN
    DECLARE @now datetime2 = SYSDATETIME();
    INSERT INTO dbo.DelegateCommissionPlans (Name, Notes, IsActive, CreatedDate, UpdatedDate)
    VALUES (N'خطة أساسية', N'1% من صافي المبيعات + 0.5% من التحصيل — عدّلها حسب سياستك', 1, @now, @now);
    DECLARE @plan int = SCOPE_IDENTITY();
    INSERT INTO dbo.DelegateCommissionRules (PlanId, Basis, RatePercent, MinAmount, CreatedDate, UpdatedDate)
    VALUES (@plan, 1, 1, 0, @now, @now), (@plan, 2, 0.5, 0, @now, @now);
END;

COMMIT TRANSACTION;
GO

SELECT
    (SELECT COUNT(*) FROM dbo.DelegateOrders)          AS Orders,
    (SELECT COUNT(*) FROM dbo.DelegateCollections)     AS Collections,
    (SELECT COUNT(*) FROM dbo.DelegateVisits)          AS Visits,
    (SELECT COUNT(*) FROM dbo.DelegateReturns)         AS [Returns],
    (SELECT COUNT(*) FROM dbo.DelegateVanMovements)    AS VanMovements,
    (SELECT COUNT(*) FROM dbo.DelegateCommissionPlans) AS CommissionPlans,
    (SELECT COUNT(*) FROM dbo.DelegateTargets)         AS Targets;
