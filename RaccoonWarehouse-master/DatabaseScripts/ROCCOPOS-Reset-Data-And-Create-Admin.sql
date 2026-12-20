/*
    ROCCOPOS reset script
    Target: the database selected by the current SQL connection.

    Preserved data:
      - dbo.Accounts
      - dbo.AppSettings
      - dbo.PermissionGroups
      - dbo.PermissionGroupPermissions
      - dbo.PermissionDefinitions / dbo.ReportPermissions / dbo.RolePermissions (legacy, if present)
      - dbo.__EFMigrationsHistory

    Deleted data:
      - every other user table in the current database
      - existing users, including their permission-group links

    The script does not create or drop a database. Run it only after selecting
    the intended database and taking a backup.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @DefaultName nvarchar(200) = N'default admin';
DECLARE @DefaultPhone nvarchar(100) = N'0788888822';
DECLARE @DefaultPassword nvarchar(4000) = N'1234';
DECLARE @Now datetime2 = SYSDATETIME();
DECLARE @DatabaseName sysname = DB_NAME();

DECLARE @Preserve TABLE
(
    SchemaName sysname NOT NULL,
    TableName sysname NOT NULL,
    PRIMARY KEY (SchemaName, TableName)
);

INSERT INTO @Preserve (SchemaName, TableName)
VALUES
    (N'dbo', N'Accounts'),
    (N'dbo', N'AppSettings'),
    (N'dbo', N'PermissionGroups'),
    (N'dbo', N'PermissionGroupPermissions'),
    (N'dbo', N'PermissionDefinitions'),
    (N'dbo', N'ReportPermissions'),
    (N'dbo', N'RolePermissions'),
    (N'dbo', N'__EFMigrationsHistory');

DECLARE @CountsBefore TABLE
(
    SchemaName sysname NOT NULL,
    TableName sysname NOT NULL,
    RowCountBefore bigint NOT NULL,
    PRIMARY KEY (SchemaName, TableName)
);

DECLARE @CountsAfter TABLE
(
    SchemaName sysname NOT NULL,
    TableName sysname NOT NULL,
    RowCountAfter bigint NOT NULL,
    PRIMARY KEY (SchemaName, TableName)
);

DECLARE @PreservedCounts TABLE
(
    SchemaName sysname NOT NULL,
    TableName sysname NOT NULL,
    PreservedRowCount bigint NULL,
    PRIMARY KEY (SchemaName, TableName)
);

DECLARE @TableSchema sysname;
DECLARE @TableName sysname;
DECLARE @ObjectId int;
DECLARE @Sql nvarchar(max);
DECLARE @RowCount bigint;

/* Count all rows that will be deleted. */
DECLARE count_before_cursor CURSOR LOCAL FAST_FORWARD FOR
SELECT s.name, t.name, t.object_id
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
WHERE t.is_ms_shipped = 0
  AND NOT EXISTS
  (
      SELECT 1
      FROM @Preserve p
      WHERE p.SchemaName = s.name AND p.TableName = t.name
  )
ORDER BY s.name, t.name;

OPEN count_before_cursor;
FETCH NEXT FROM count_before_cursor INTO @TableSchema, @TableName, @ObjectId;

WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Sql = N'SELECT @Count = COUNT_BIG(*) FROM ' + QUOTENAME(@TableSchema) + N'.' + QUOTENAME(@TableName) + N';';
    SET @RowCount = 0;
    EXEC sys.sp_executesql @Sql, N'@Count bigint OUTPUT', @Count = @RowCount OUTPUT;

    INSERT INTO @CountsBefore (SchemaName, TableName, RowCountBefore)
    VALUES (@TableSchema, @TableName, @RowCount);

    FETCH NEXT FROM count_before_cursor INTO @TableSchema, @TableName, @ObjectId;
END;

CLOSE count_before_cursor;
DEALLOCATE count_before_cursor;

SELECT N'Before reset' AS [Phase], @DatabaseName AS [DatabaseName], SchemaName, TableName, RowCountBefore AS [RowCount]
FROM @CountsBefore
ORDER BY SchemaName, TableName;

BEGIN TRY
    IF OBJECT_ID(N'dbo.[User]', N'U') IS NULL
        THROW 51000, 'ROCCOPOS User table is missing. Apply the database setup/update script first.', 1;

    IF OBJECT_ID(N'dbo.PermissionGroups', N'U') IS NULL
       OR OBJECT_ID(N'dbo.PermissionGroupPermissions', N'U') IS NULL
       OR OBJECT_ID(N'dbo.UserPermissionGroups', N'U') IS NULL
        THROW 51001, 'ROCCOPOS permission tables are missing. Apply the database setup/update script first.', 1;

    BEGIN TRANSACTION;

    /* Disable constraints temporarily so the script is independent of FK order. */
    DECLARE disable_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT s.name, t.name
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    WHERE t.is_ms_shipped = 0;

    OPEN disable_cursor;
    FETCH NEXT FROM disable_cursor INTO @TableSchema, @TableName;

    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @Sql = N'ALTER TABLE ' + QUOTENAME(@TableSchema) + N'.' + QUOTENAME(@TableName) + N' NOCHECK CONSTRAINT ALL;';
        EXEC sys.sp_executesql @Sql;
        FETCH NEXT FROM disable_cursor INTO @TableSchema, @TableName;
    END;

    CLOSE disable_cursor;
    DEALLOCATE disable_cursor;

    /* Delete every non-preserved table, including User and UserPermissionGroups. */
    DECLARE delete_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT s.name, t.name
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    WHERE t.is_ms_shipped = 0
      AND NOT EXISTS
      (
          SELECT 1
          FROM @Preserve p
          WHERE p.SchemaName = s.name AND p.TableName = t.name
      )
    ORDER BY s.name, t.name;

    OPEN delete_cursor;
    FETCH NEXT FROM delete_cursor INTO @TableSchema, @TableName;

    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @Sql = N'DELETE FROM ' + QUOTENAME(@TableSchema) + N'.' + QUOTENAME(@TableName) + N';';
        EXEC sys.sp_executesql @Sql;
        FETCH NEXT FROM delete_cursor INTO @TableSchema, @TableName;
    END;

    CLOSE delete_cursor;
    DEALLOCATE delete_cursor;

    /* Reset identity values for emptied tables. */
    DECLARE identity_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT DISTINCT s.name, t.name
    FROM sys.identity_columns i
    JOIN sys.tables t ON t.object_id = i.object_id
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    WHERE t.is_ms_shipped = 0
      AND NOT EXISTS
      (
          SELECT 1
          FROM @Preserve p
          WHERE p.SchemaName = s.name AND p.TableName = t.name
      );

    OPEN identity_cursor;
    FETCH NEXT FROM identity_cursor INTO @TableSchema, @TableName;

    WHILE @@FETCH_STATUS = 0
    BEGIN
        /* DBCC CHECKIDENT expects the qualified object name as a string literal. */
        SET @Sql = N'DBCC CHECKIDENT (N''' + REPLACE(@TableSchema + N'.' + @TableName, N'''', N'''''') + N''', RESEED, 0) WITH NO_INFOMSGS;';
        EXEC sys.sp_executesql @Sql;
        FETCH NEXT FROM identity_cursor INTO @TableSchema, @TableName;
    END;

    CLOSE identity_cursor;
    DEALLOCATE identity_cursor;

    /* Create the default login user. UserNumber is generated by the database sequence. */
    IF OBJECT_ID(N'dbo.[User]', N'U') IS NOT NULL
    BEGIN
        INSERT INTO dbo.[User]
        (
            [Name], [PhoneNumber], [Password], [Role], [CreatedDate], [UpdatedDate],
            [CreditLimit], [CreditDays], [OpeningBalance], [CurrentBalance], [CreditStatus]
        )
        VALUES
        (
            @DefaultName, @DefaultPhone, @DefaultPassword, 0, @Now, @Now,
            0, 0, 0, 0, 0
        );
    END;

    DECLARE @DefaultUserId int = CONVERT(int, SCOPE_IDENTITY());
    DECLARE @AdminGroupId int = NULL;

    /* Ensure the protected administrator group exists. */
    IF @DefaultUserId IS NOT NULL
    BEGIN
        SELECT TOP (1) @AdminGroupId = [Id]
        FROM dbo.PermissionGroups
        WHERE [IsProtectedAdministrator] = 1;

        IF @AdminGroupId IS NULL
        BEGIN
            INSERT INTO dbo.PermissionGroups
            ([Name], [Description], [IsActive], [IsProtectedAdministrator], [CreatedDate], [UpdatedDate])
            VALUES
            (N'Protected Administrator', N'Full system access', 1, 1, @Now, @Now);

            SET @AdminGroupId = CONVERT(int, SCOPE_IDENTITY());
        END
        ELSE
        BEGIN
            UPDATE dbo.PermissionGroups
            SET [IsActive] = 1,
                [IsProtectedAdministrator] = 1,
                [UpdatedDate] = @Now
            WHERE [Id] = @AdminGroupId;
        END;

        /* All current and legacy permission keys, at PermissionLevel.Admin = 3. */
        DECLARE @PermissionKeys TABLE (AreaKey nvarchar(200) NOT NULL PRIMARY KEY);
        INSERT INTO @PermissionKeys (AreaKey)
        VALUES
            (N'Sales'), (N'Sales.PointOfSale'), (N'Sales.SalesInvoices'), (N'Sales.SalesReports'),
            (N'Inventory'), (N'Inventory.Products'), (N'Inventory.StockOperations'), (N'Inventory.StockReports'), (N'Inventory.Warehouses'), (N'Inventory.Categories'), (N'Inventory.StockAdjustments'),
            (N'Purchasing'), (N'Purchasing.PurchaseInvoices'), (N'Purchasing.PurchaseOrders'), (N'Purchasing.PurchaseRequests'), (N'Purchasing.Suppliers'), (N'Purchasing.PurchaseReports'),
            (N'Accounting'), (N'Accounting.ChartOfAccounts'), (N'Accounting.FinancialTransactions'), (N'Accounting.Receipts'), (N'Accounting.Payments'), (N'Accounting.FinancialReports'),
            (N'Customers'), (N'Customers.CustomerProfiles'), (N'Customers.CustomerRequests'), (N'Customers.LostCustomers'),
            (N'Insurance'), (N'Insurance.Management'),
            (N'Employees'), (N'Employees.EmployeeProfiles'), (N'Employees.ShiftManagement'),
            (N'GoalsTasks'), (N'GoalsTasks.Goals'), (N'GoalsTasks.TeamTasks'), (N'GoalsTasks.MyTasks'),
            (N'HR'), (N'HR.Attendance'), (N'HR.Leaves'), (N'HR.Payroll'), (N'HR.HRReports'), (N'HR.Reports'),
            (N'Users'), (N'Users.UserManagement'),
            (N'Settings'), (N'Settings.ModuleManagement'), (N'Settings.SystemConfiguration'), (N'Settings.AuditLogs'), (N'Settings.PermissionManagement'),
            (N'POS'), (N'Products'), (N'Suppliers'), (N'Reports'), (N'Shifts'), (N'Modules'), (N'Permissions');

        UPDATE p
        SET [Level] = 3,
            [UpdatedDate] = @Now
        FROM dbo.PermissionGroupPermissions p
        JOIN @PermissionKeys k ON k.AreaKey = p.AreaKey
        WHERE p.PermissionGroupId = @AdminGroupId;

        INSERT INTO dbo.PermissionGroupPermissions
        ([PermissionGroupId], [AreaKey], [Level], [CreatedDate], [UpdatedDate])
        SELECT @AdminGroupId, k.AreaKey, 3, @Now, @Now
        FROM @PermissionKeys k
        WHERE NOT EXISTS
        (
            SELECT 1
            FROM dbo.PermissionGroupPermissions p
            WHERE p.PermissionGroupId = @AdminGroupId
              AND p.AreaKey = k.AreaKey
        );

        INSERT INTO dbo.UserPermissionGroups
        ([UserId], [PermissionGroupId], [CreatedDate], [UpdatedDate])
        VALUES (@DefaultUserId, @AdminGroupId, @Now, @Now);
    END;

    /* Re-enable and validate all foreign keys after the reset and seed. */
    DECLARE enable_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT s.name, t.name
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    WHERE t.is_ms_shipped = 0;

    OPEN enable_cursor;
    FETCH NEXT FROM enable_cursor INTO @TableSchema, @TableName;

    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @Sql = N'ALTER TABLE ' + QUOTENAME(@TableSchema) + N'.' + QUOTENAME(@TableName) + N' WITH CHECK CHECK CONSTRAINT ALL;';
        EXEC sys.sp_executesql @Sql;
        FETCH NEXT FROM enable_cursor INTO @TableSchema, @TableName;
    END;

    CLOSE enable_cursor;
    DEALLOCATE enable_cursor;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

/* Counts after reset and preserved-table counts. */
DECLARE count_after_cursor CURSOR LOCAL FAST_FORWARD FOR
SELECT s.name, t.name, t.object_id
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
WHERE t.is_ms_shipped = 0
  AND NOT EXISTS
  (
      SELECT 1
      FROM @Preserve p
      WHERE p.SchemaName = s.name AND p.TableName = t.name
  )
ORDER BY s.name, t.name;

OPEN count_after_cursor;
FETCH NEXT FROM count_after_cursor INTO @TableSchema, @TableName, @ObjectId;

WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Sql = N'SELECT @Count = COUNT_BIG(*) FROM ' + QUOTENAME(@TableSchema) + N'.' + QUOTENAME(@TableName) + N';';
    SET @RowCount = 0;
    EXEC sys.sp_executesql @Sql, N'@Count bigint OUTPUT', @Count = @RowCount OUTPUT;

    INSERT INTO @CountsAfter (SchemaName, TableName, RowCountAfter)
    VALUES (@TableSchema, @TableName, @RowCount);

    FETCH NEXT FROM count_after_cursor INTO @TableSchema, @TableName, @ObjectId;
END;

CLOSE count_after_cursor;
DEALLOCATE count_after_cursor;

SELECT
    COALESCE(b.SchemaName, a.SchemaName) AS SchemaName,
    COALESCE(b.TableName, a.TableName) AS TableName,
    ISNULL(b.RowCountBefore, 0) AS RowCountBefore,
    ISNULL(a.RowCountAfter, 0) AS RowCountAfter
FROM @CountsBefore b
FULL JOIN @CountsAfter a
    ON a.SchemaName = b.SchemaName AND a.TableName = b.TableName
ORDER BY SchemaName, TableName;

DECLARE preserved_count_cursor CURSOR LOCAL FAST_FORWARD FOR
SELECT p.SchemaName, p.TableName
FROM @Preserve p
WHERE OBJECT_ID(QUOTENAME(p.SchemaName) + N'.' + QUOTENAME(p.TableName), N'U') IS NOT NULL;

OPEN preserved_count_cursor;
FETCH NEXT FROM preserved_count_cursor INTO @TableSchema, @TableName;

WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Sql = N'SELECT @Count = COUNT_BIG(*) FROM ' + QUOTENAME(@TableSchema) + N'.' + QUOTENAME(@TableName) + N';';
    SET @RowCount = 0;
    EXEC sys.sp_executesql @Sql, N'@Count bigint OUTPUT', @Count = @RowCount OUTPUT;

    INSERT INTO @PreservedCounts (SchemaName, TableName, PreservedRowCount)
    VALUES (@TableSchema, @TableName, @RowCount);

    FETCH NEXT FROM preserved_count_cursor INTO @TableSchema, @TableName;
END;

CLOSE preserved_count_cursor;
DEALLOCATE preserved_count_cursor;

SELECT SchemaName, TableName, PreservedRowCount
FROM @PreservedCounts
ORDER BY SchemaName, TableName;

SELECT
    @DatabaseName AS DatabaseName,
    @DefaultName AS DefaultUserName,
    @DefaultPhone AS DefaultUserPhone,
    N'Admin permissions seeded at level 3' AS PermissionResult;
