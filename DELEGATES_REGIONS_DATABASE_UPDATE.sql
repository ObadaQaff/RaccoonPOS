/* =====================================================================
   Delegates: zones + several regions per delegate + customer region
   Safe to run more than once. Changes no existing data.
   Run BEFORE starting the new POS build.
   ===================================================================== */
SET XACT_ABORT ON;
BEGIN TRAN;

-- 1) Zone -> regions (two levels): a region may belong to a parent region (the zone).
IF COL_LENGTH('dbo.SalesRegions', 'ParentId') IS NULL
    ALTER TABLE dbo.SalesRegions ADD ParentId INT NULL
        CONSTRAINT FK_SalesRegions_Parent REFERENCES dbo.SalesRegions(Id);

-- 2) Each customer belongs to one sales region (optional).
IF COL_LENGTH('dbo.[User]', 'SalesRegionId') IS NULL
    ALTER TABLE dbo.[User] ADD SalesRegionId INT NULL
        CONSTRAINT FK_User_SalesRegion REFERENCES dbo.SalesRegions(Id);

-- 3) Delegate <-> regions (many to many).
IF OBJECT_ID('dbo.DelegateRegions', 'U') IS NULL
    CREATE TABLE dbo.DelegateRegions (
        Id          INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DelegateRegions PRIMARY KEY,
        DelegateId  INT NOT NULL CONSTRAINT FK_DelegateRegions_Delegate REFERENCES dbo.[Delegate](Id) ON DELETE CASCADE,
        RegionId    INT NOT NULL CONSTRAINT FK_DelegateRegions_Region REFERENCES dbo.SalesRegions(Id),
        CreatedDate DATETIME2 NOT NULL CONSTRAINT DF_DelegateRegions_CreatedDate DEFAULT SYSDATETIME(),
        UpdatedDate DATETIME2 NOT NULL CONSTRAINT DF_DelegateRegions_UpdatedDate DEFAULT SYSDATETIME(),
        CONSTRAINT UX_DelegateRegions_DelegateId_RegionId UNIQUE (DelegateId, RegionId)
    );

COMMIT;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DelegateRegions_RegionId' AND object_id = OBJECT_ID('dbo.DelegateRegions'))
    CREATE INDEX IX_DelegateRegions_RegionId ON dbo.DelegateRegions(RegionId);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_User_SalesRegionId' AND object_id = OBJECT_ID('dbo.[User]'))
    CREATE INDEX IX_User_SalesRegionId ON dbo.[User](SalesRegionId) WHERE SalesRegionId IS NOT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SalesRegions_ParentId' AND object_id = OBJECT_ID('dbo.SalesRegions'))
    CREATE INDEX IX_SalesRegions_ParentId ON dbo.SalesRegions(ParentId);
GO

-- 4) Migration: the single region each delegate has today moves to the new table.
INSERT INTO dbo.DelegateRegions (DelegateId, RegionId)
SELECT d.Id, d.RegionId
FROM dbo.[Delegate] d
WHERE d.RegionId IS NOT NULL
  AND EXISTS (SELECT 1 FROM dbo.SalesRegions r WHERE r.Id = d.RegionId)
  AND NOT EXISTS (SELECT 1 FROM dbo.DelegateRegions x WHERE x.DelegateId = d.Id AND x.RegionId = d.RegionId);
GO
