/*
    Delegates phase 0 — capabilities, profiles (templates), sales regions, customer assignment, settings.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new Delegate columns.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.[Delegate]', N'U') IS NULL  THROW 51000, 'dbo.Delegate does not exist. Stop and verify the database.', 1;
IF OBJECT_ID(N'dbo.[User]', N'U') IS NULL      THROW 51001, 'dbo.User does not exist. Stop and verify the database.', 1;
IF OBJECT_ID(N'dbo.Warehouse', N'U') IS NULL   THROW 51002, 'dbo.Warehouse does not exist. Stop and verify the database.', 1;
IF OBJECT_ID(N'dbo.Employees', N'U') IS NULL   THROW 51003, 'dbo.Employees does not exist. Stop and verify the database.', 1;
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NULL THROW 51004, 'dbo.AppSettings does not exist. Stop and verify the database.', 1;

/* 1) Sales regions */
IF OBJECT_ID(N'dbo.SalesRegions', N'U') IS NULL
    CREATE TABLE dbo.SalesRegions
    (
        Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesRegions PRIMARY KEY,
        Code        nvarchar(50)   NULL,
        Name        nvarchar(200)  NOT NULL,
        Notes       nvarchar(1000) NULL,
        IsActive    bit NOT NULL CONSTRAINT DF_SalesRegions_IsActive  DEFAULT (1),
        IsDeleted   bit NOT NULL CONSTRAINT DF_SalesRegions_IsDeleted DEFAULT (0),
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_SalesRegions_Name' AND object_id = OBJECT_ID(N'dbo.SalesRegions'))
    EXEC(N'CREATE UNIQUE INDEX UX_SalesRegions_Name ON dbo.SalesRegions (Name) WHERE IsDeleted = 0;');

/* 2) Delegate profiles (templates) */
IF OBJECT_ID(N'dbo.DelegateProfiles', N'U') IS NULL
    CREATE TABLE dbo.DelegateProfiles
    (
        Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateProfiles PRIMARY KEY,
        Name               nvarchar(200)  NOT NULL,
        Description        nvarchar(1000) NULL,
        CanPreSell         bit NOT NULL CONSTRAINT DF_DelegateProfiles_CanPreSell      DEFAULT (0),
        CanVanSell         bit NOT NULL CONSTRAINT DF_DelegateProfiles_CanVanSell      DEFAULT (0),
        CanDeliver         bit NOT NULL CONSTRAINT DF_DelegateProfiles_CanDeliver      DEFAULT (0),
        CanCollect         bit NOT NULL CONSTRAINT DF_DelegateProfiles_CanCollect      DEFAULT (0),
        CanReturn          bit NOT NULL CONSTRAINT DF_DelegateProfiles_CanReturn       DEFAULT (0),
        CanAddCustomers    bit NOT NULL CONSTRAINT DF_DelegateProfiles_CanAddCustomers DEFAULT (0),
        MaxDiscountPercent decimal(18,6) NULL,
        CashCustodyLimit   decimal(18,6) NULL,
        IsActive           bit NOT NULL CONSTRAINT DF_DelegateProfiles_IsActive  DEFAULT (1),
        IsDeleted          bit NOT NULL CONSTRAINT DF_DelegateProfiles_IsDeleted DEFAULT (0),
        CreatedDate        datetime2 NOT NULL,
        UpdatedDate        datetime2 NOT NULL
    );

/* 3) New Delegate columns */
IF COL_LENGTH(N'dbo.Delegate', N'EmployeeId')         IS NULL ALTER TABLE dbo.[Delegate] ADD EmployeeId int NULL;
IF COL_LENGTH(N'dbo.Delegate', N'IsExternal')         IS NULL ALTER TABLE dbo.[Delegate] ADD IsExternal bit NOT NULL CONSTRAINT DF_Delegate_IsExternal DEFAULT (0);
IF COL_LENGTH(N'dbo.Delegate', N'ExternalPartyId')    IS NULL ALTER TABLE dbo.[Delegate] ADD ExternalPartyId int NULL;
IF COL_LENGTH(N'dbo.Delegate', N'ProfileId')          IS NULL ALTER TABLE dbo.[Delegate] ADD ProfileId int NULL;
IF COL_LENGTH(N'dbo.Delegate', N'CanPreSell')         IS NULL ALTER TABLE dbo.[Delegate] ADD CanPreSell bit NOT NULL CONSTRAINT DF_Delegate_CanPreSell DEFAULT (0);
IF COL_LENGTH(N'dbo.Delegate', N'CanVanSell')         IS NULL ALTER TABLE dbo.[Delegate] ADD CanVanSell bit NOT NULL CONSTRAINT DF_Delegate_CanVanSell DEFAULT (0);
IF COL_LENGTH(N'dbo.Delegate', N'CanDeliver')         IS NULL ALTER TABLE dbo.[Delegate] ADD CanDeliver bit NOT NULL CONSTRAINT DF_Delegate_CanDeliver DEFAULT (0);
IF COL_LENGTH(N'dbo.Delegate', N'CanCollect')         IS NULL ALTER TABLE dbo.[Delegate] ADD CanCollect bit NOT NULL CONSTRAINT DF_Delegate_CanCollect DEFAULT (0);
IF COL_LENGTH(N'dbo.Delegate', N'CanReturn')          IS NULL ALTER TABLE dbo.[Delegate] ADD CanReturn bit NOT NULL CONSTRAINT DF_Delegate_CanReturn DEFAULT (0);
IF COL_LENGTH(N'dbo.Delegate', N'CanAddCustomers')    IS NULL ALTER TABLE dbo.[Delegate] ADD CanAddCustomers bit NOT NULL CONSTRAINT DF_Delegate_CanAddCustomers DEFAULT (0);
IF COL_LENGTH(N'dbo.Delegate', N'VanWarehouseId')     IS NULL ALTER TABLE dbo.[Delegate] ADD VanWarehouseId int NULL;
IF COL_LENGTH(N'dbo.Delegate', N'VehiclePlate')       IS NULL ALTER TABLE dbo.[Delegate] ADD VehiclePlate nvarchar(50) NULL;
IF COL_LENGTH(N'dbo.Delegate', N'MaxDiscountPercent') IS NULL ALTER TABLE dbo.[Delegate] ADD MaxDiscountPercent decimal(18,6) NULL;
IF COL_LENGTH(N'dbo.Delegate', N'CashCustodyLimit')   IS NULL ALTER TABLE dbo.[Delegate] ADD CashCustodyLimit decimal(18,6) NULL;

/* 4) Delegate <-> customer assignment */
IF OBJECT_ID(N'dbo.DelegateCustomers', N'U') IS NULL
    CREATE TABLE dbo.DelegateCustomers
    (
        Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateCustomers PRIMARY KEY,
        DelegateId  int NOT NULL,
        CustomerId  int NOT NULL,
        Notes       nvarchar(500) NULL,
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL,
        CONSTRAINT FK_DelegateCustomers_Delegate_DelegateId FOREIGN KEY (DelegateId) REFERENCES dbo.[Delegate] (Id) ON DELETE CASCADE,
        CONSTRAINT FK_DelegateCustomers_User_CustomerId     FOREIGN KEY (CustomerId) REFERENCES dbo.[User] (Id)
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DelegateCustomers_DelegateId_CustomerId' AND object_id = OBJECT_ID(N'dbo.DelegateCustomers'))
    EXEC(N'CREATE UNIQUE INDEX UX_DelegateCustomers_DelegateId_CustomerId ON dbo.DelegateCustomers (DelegateId, CustomerId);');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DelegateCustomers_CustomerId' AND object_id = OBJECT_ID(N'dbo.DelegateCustomers'))
    EXEC(N'CREATE INDEX IX_DelegateCustomers_CustomerId ON dbo.DelegateCustomers (CustomerId);');

/* 5) Old free-text region -> SalesRegions
      a) clear RegionId values that do not point to a real region (old text parsed as number)
      b) create a region for every distinct AreaName
      c) link delegates to their region by name */
EXEC(N'UPDATE d SET d.RegionId = NULL
       FROM dbo.[Delegate] d
       WHERE d.RegionId IS NOT NULL
         AND NOT EXISTS (SELECT 1 FROM dbo.SalesRegions r WHERE r.Id = d.RegionId);');

EXEC(N'INSERT INTO dbo.SalesRegions (Name, IsActive, IsDeleted, CreatedDate, UpdatedDate)
       SELECT x.Name, 1, 0, SYSDATETIME(), SYSDATETIME()
       FROM (SELECT DISTINCT LTRIM(RTRIM(d.AreaName)) AS Name
             FROM dbo.[Delegate] d
             WHERE NULLIF(LTRIM(RTRIM(d.AreaName)), N'''') IS NOT NULL) x
       WHERE NOT EXISTS (SELECT 1 FROM dbo.SalesRegions r WHERE r.IsDeleted = 0 AND r.Name = x.Name);');

EXEC(N'UPDATE d SET d.RegionId = r.Id
       FROM dbo.[Delegate] d
       JOIN dbo.SalesRegions r ON r.IsDeleted = 0 AND r.Name = LTRIM(RTRIM(d.AreaName))
       WHERE d.RegionId IS NULL;');

/* 6) Capabilities from the old single DelegateType (only delegates that have none yet)
      1 Sales, 2 Delivery, 3 Collection, 4 OutdoorSales, 5 General */
EXEC(N'UPDATE dbo.[Delegate] SET
           CanPreSell = CASE WHEN DelegateType IN (1, 4, 5) THEN 1 ELSE 0 END,
           CanDeliver = CASE WHEN DelegateType IN (2, 4)    THEN 1 ELSE 0 END,
           CanCollect = CASE WHEN DelegateType IN (3, 4, 5) THEN 1 ELSE 0 END,
           CanReturn  = CASE WHEN DelegateType IN (4)       THEN 1 ELSE 0 END
       WHERE CanPreSell = 0 AND CanVanSell = 0 AND CanDeliver = 0
         AND CanCollect = 0 AND CanReturn = 0 AND CanAddCustomers = 0;');

/* 7) Default templates (only when the table is empty) */
EXEC(N'IF NOT EXISTS (SELECT 1 FROM dbo.DelegateProfiles)
       INSERT INTO dbo.DelegateProfiles
           (Name, Description, CanPreSell, CanVanSell, CanDeliver, CanCollect, CanReturn, CanAddCustomers, IsActive, IsDeleted, CreatedDate, UpdatedDate)
       VALUES
           (N''مندوب مبيعات (طلبيات)'', N''يأخذ طلبيات مسبقة ويحصّل ويطلب مرتجعات'', 1, 0, 0, 1, 1, 1, 1, 0, SYSDATETIME(), SYSDATETIME()),
           (N''مندوب سيارة (بيع مباشر)'', N''يبيع من مستودع السيارة ويوصل ويحصّل'',  1, 1, 1, 1, 1, 1, 1, 0, SYSDATETIME(), SYSDATETIME()),
           (N''موزع / توصيل'',           N''يستلم توصيلات ويحصّل عند التسليم'',      0, 0, 1, 1, 0, 0, 1, 0, SYSDATETIME(), SYSDATETIME()),
           (N''محصّل'',                  N''تحصيل فقط'',                             0, 0, 0, 1, 0, 0, 1, 0, SYSDATETIME(), SYSDATETIME()),
           (N''شامل'',                   N''كل الصلاحيات'',                          1, 1, 1, 1, 1, 1, 1, 0, SYSDATETIME(), SYSDATETIME());');

/* 8) Delegate foreign keys and indexes */
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Delegate_Employees_EmployeeId')
    EXEC(N'ALTER TABLE dbo.[Delegate] ADD CONSTRAINT FK_Delegate_Employees_EmployeeId FOREIGN KEY (EmployeeId) REFERENCES dbo.Employees (Id);');
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Delegate_User_ExternalPartyId')
    EXEC(N'ALTER TABLE dbo.[Delegate] ADD CONSTRAINT FK_Delegate_User_ExternalPartyId FOREIGN KEY (ExternalPartyId) REFERENCES dbo.[User] (Id);');
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Delegate_DelegateProfiles_ProfileId')
    EXEC(N'ALTER TABLE dbo.[Delegate] ADD CONSTRAINT FK_Delegate_DelegateProfiles_ProfileId FOREIGN KEY (ProfileId) REFERENCES dbo.DelegateProfiles (Id);');
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Delegate_SalesRegions_RegionId')
    EXEC(N'ALTER TABLE dbo.[Delegate] ADD CONSTRAINT FK_Delegate_SalesRegions_RegionId FOREIGN KEY (RegionId) REFERENCES dbo.SalesRegions (Id);');
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Delegate_Warehouse_VanWarehouseId')
    EXEC(N'ALTER TABLE dbo.[Delegate] ADD CONSTRAINT FK_Delegate_Warehouse_VanWarehouseId FOREIGN KEY (VanWarehouseId) REFERENCES dbo.Warehouse (Id);');

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Delegate_EmployeeId' AND object_id = OBJECT_ID(N'dbo.[Delegate]'))
    EXEC(N'CREATE UNIQUE INDEX UX_Delegate_EmployeeId ON dbo.[Delegate] (EmployeeId) WHERE EmployeeId IS NOT NULL;');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Delegate_RegionId' AND object_id = OBJECT_ID(N'dbo.[Delegate]'))
    EXEC(N'CREATE INDEX IX_Delegate_RegionId ON dbo.[Delegate] (RegionId);');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Delegate_VanWarehouseId' AND object_id = OBJECT_ID(N'dbo.[Delegate]'))
    EXEC(N'CREATE INDEX IX_Delegate_VanWarehouseId ON dbo.[Delegate] (VanWarehouseId);');

/* 9) System settings (defaults) */
EXEC(N'INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
       SELECT s.[Key], s.[Value], s.[Description], SYSDATETIME(), SYSDATETIME()
       FROM (VALUES
           (N''Delegates.AllowPreSale'',              N''True'',  N''Allow pre-sale orders system-wide.''),
           (N''Delegates.AllowVanSale'',              N''True'',  N''Allow van sales system-wide.''),
           (N''Delegates.OrderApprovalMode'',         N''1'',     N''1 = manual approval, 2 = auto-approve within limits.''),
           (N''Delegates.DefaultMaxDiscountPercent'', N''0'',     N''Default max discount % for delegates without their own limit.''),
           (N''Delegates.DefaultCashCustodyLimit'',   N''0'',     N''Default cash custody limit (0 = no limit).'')
       ) s([Key], [Value], [Description])
       WHERE NOT EXISTS (SELECT 1 FROM dbo.AppSettings a WHERE a.[Key] = s.[Key]);');

COMMIT TRANSACTION;
GO

/* Verification */
SELECT
    (SELECT COUNT(*) FROM dbo.SalesRegions)      AS Regions,
    (SELECT COUNT(*) FROM dbo.DelegateProfiles)  AS Profiles,
    (SELECT COUNT(*) FROM dbo.DelegateCustomers) AS Assignments,
    (SELECT COUNT(*) FROM dbo.[Delegate] WHERE CanPreSell = 0 AND CanVanSell = 0 AND CanDeliver = 0
                                           AND CanCollect = 0 AND CanReturn = 0 AND CanAddCustomers = 0) AS DelegatesWithoutCapabilities;
