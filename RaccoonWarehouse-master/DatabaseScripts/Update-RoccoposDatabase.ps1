<#
    Update-RoccoposDatabase.ps1
    Applies every ROCCOPOS database update in the right order and completes only what is missing.
    Safe to run more than once.

    Local server (creates the database if missing, takes a COPY_ONLY backup first unless -NoBackup):
      .\Update-RoccoposDatabase.ps1 -Server ".\SQLEXPRESS" -Database "RaccoonWarehouse"
      .\Update-RoccoposDatabase.ps1 -Server "host" -Database "db" -SqlUser sa -SqlPassword "..."

    Full connection string (hosted databases: no create, no backup - back up from the hosting panel first):
      .\Update-RoccoposDatabase.ps1 -ConnectionString "Data Source=...;Initial Catalog=...;User Id=...;Password=...;Encrypt=True;TrustServerCertificate=True;"

    Add -ListOnly to see what is missing without changing anything.

    Regenerate the SSMS file (ROCCOPOS-Full-Update-SSMS.sql) from $Steps, no database needed:
      .\Update-RoccoposDatabase.ps1 -ExportSsms
#>
[CmdletBinding(DefaultParameterSetName = 'Server')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Server')][string]$Server,
    [Parameter(Mandatory = $true, ParameterSetName = 'Server')][string]$Database,
    [Parameter(ParameterSetName = 'Server')][string]$SqlUser,
    [Parameter(ParameterSetName = 'Server')][string]$SqlPassword,
    [Parameter(ParameterSetName = 'Server')][switch]$NoBackup,
    [Parameter(Mandatory = $true, ParameterSetName = 'ConnectionString')][string]$ConnectionString,
    [Parameter(Mandatory = $true, ParameterSetName = 'ExportSsms')][switch]$ExportSsms,
    [switch]$Force,
    [switch]$ListOnly
)

$ErrorActionPreference = 'Stop'
$Repo  = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$Setup = Join-Path $PSScriptRoot 'ROCCOPOS-Database-Setup.sql'
$SplitMigration = '20261206130000_AddGoalsTasksModule'

# Order matters: Employees/Permissions must exist before setup part 2 (WorkGoals/WorkTasks reference Employees,
# and it seeds PermissionGroupPermissions).
# Not included on purpose: SPIDER_PHARMACY_PURCHASES (covered by EF), POS_SEARCH_STAGE1_INDEXES (targets tables
# that are not in this schema), RemoveLegacy* (destructive), demo/seed/export/reset scripts.
$Steps = @(
    @{ Name = 'EF setup part 1';                 Setup = 1 }
    @{ Name = 'AddEmployeesModule';              File = 'RaccoonWarehouse.Data\Migrations\AddEmployeesModule.sql' }
    @{ Name = 'AddHrModule';                     File = 'RaccoonWarehouse.Data\Migrations\AddHrModule.sql' }
    @{ Name = 'AddPermissionsModule';            File = 'RaccoonWarehouse.Data\Migrations\AddPermissionsModule.sql' }
    @{ Name = 'AddPermissionCategories';         File = 'RaccoonWarehouse.Data\Migrations\AddPermissionCategories.sql' }
    @{ Name = 'EF setup part 2';                 Setup = 2 }
    @{ Name = 'EF_20261217_GOALS_TASKS';         File = 'RaccoonWarehouse-master\DatabaseScripts\EF_20261217_GOALS_TASKS_DATABASE_UPDATE.sql' }
    @{ Name = 'FRACTIONAL_SALE_PRODUCT_UNITS';   File = 'FRACTIONAL_SALE_PRODUCT_UNITS_DATABASE_UPDATE.sql' }
    @{ Name = 'CASHIER_SESSION_SETTLEMENT';      File = 'CASHIER_SESSION_SETTLEMENT_DATABASE_UPDATE.sql' }
    @{ Name = 'POS_ROW_COLOR_RULES';             File = 'POS_ROW_COLOR_RULES_DATABASE_UPDATE.sql' }
    @{ Name = 'CASHIER_SESSION_EMPLOYEE';        File = 'CASHIER_SESSION_EMPLOYEE_DATABASE_UPDATE.sql' }
    @{ Name = 'ATTENDANCE_MULTIPLE_RECORDS';     File = 'ATTENDANCE_MULTIPLE_RECORDS_PER_DAY_DATABASE_UPDATE.sql' }
    @{ Name = 'CASHIER_SESSION_ACTIVE_UNIQUE';   File = 'CASHIER_SESSION_ACTIVE_UNIQUE_DATABASE_UPDATE.sql' }
    @{ Name = 'DELEGATES_PHASE0';                File = 'DELEGATES_PHASE0_DATABASE_UPDATE.sql' }
    @{ Name = 'PUBLIC_HOLIDAYS';                 File = 'PUBLIC_HOLIDAYS_DATABASE_UPDATE.sql' }
    @{ Name = 'DELEGATES_PHASES1_5';             File = 'DELEGATES_PHASES1_5_DATABASE_UPDATE.sql' }
    @{ Name = 'LEAVE_BALANCES';                  File = 'LEAVE_BALANCES_DATABASE_UPDATE.sql' }
    @{ Name = 'LEAVE_RULES_SETTINGS';            File = 'LEAVE_RULES_SETTINGS_DATABASE_UPDATE.sql' }
    @{ Name = 'PERMISSION_OPERATIONS_PHASE_A';   File = 'PERMISSION_OPERATIONS_PHASE_A_DATABASE_UPDATE.sql' }
    @{ Name = 'DELEGATES_REGIONS';               File = 'DELEGATES_REGIONS_DATABASE_UPDATE.sql' }
    @{ Name = 'GOALS_TASKS_PHASE3';              File = 'GOALS_TASKS_PHASE3_DATABASE_UPDATE.sql' }
    @{ Name = 'GOALS_TASKS_PHASE4';              File = 'GOALS_TASKS_PHASE4_DATABASE_UPDATE.sql' }
    @{ Name = 'PERMISSION_LEVEL_NONE_FIX';       File = 'PERMISSION_LEVEL_NONE_FIX_DATABASE_UPDATE.sql' }
    @{ Name = 'PAYROLL_ATTENDANCE';              File = 'PAYROLL_ATTENDANCE_DATABASE_UPDATE.sql' }
    @{ Name = 'REPORT_PERIOD_LIMIT';             File = 'REPORT_PERIOD_LIMIT_DATABASE_UPDATE.sql' }
    @{ Name = 'LOST_CUSTOMERS_FOLLOWUP';         File = 'LOST_CUSTOMERS_FOLLOWUP_DATABASE_UPDATE.sql' }
    @{ Name = 'ANNOUNCEMENTS';                   File = 'ANNOUNCEMENTS_DATABASE_UPDATE.sql' }
    @{ Name = 'POS_RETAIL_LINE_SNAPSHOT';        File = 'POS_RETAIL_LINE_SNAPSHOT_DATABASE_UPDATE.sql' }
    @{ Name = 'USER_NOTIFICATIONS';              File = 'USER_NOTIFICATIONS_DATABASE_UPDATE.sql' }
    @{ Name = 'ANNOUNCEMENTS_MEDIA';             File = 'ANNOUNCEMENTS_MEDIA_DATABASE_UPDATE.sql' }
    @{ Name = 'STOCK_LOT_UNIT_FACTOR_FIX';       File = 'STOCK_LOT_UNIT_FACTOR_FIX_DATABASE_UPDATE.sql' }
    @{ Name = 'ANNOUNCEMENTS_MEDIA_ROTATION';    File = 'ANNOUNCEMENTS_MEDIA_ROTATION_DATABASE_UPDATE.sql' }
    @{ Name = 'OPENING_CHECKS';                  File = 'OPENING_CHECKS_DATABASE_UPDATE.sql' }
    @{ Name = 'WAREHOUSE_COST_CENTER';           File = 'WAREHOUSE_COST_CENTER_DATABASE_UPDATE.sql' }
)

function New-Connection([string]$db) {
    if ($ConnectionString) {
        $cs = $ConnectionString
    }
    else {
        $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
        $b['Data Source'] = $Server
        $b['Initial Catalog'] = $db
        if ($SqlUser) { $b['User ID'] = $SqlUser; $b['Password'] = $SqlPassword } else { $b['Integrated Security'] = $true }
        $b['Encrypt'] = $true
        $b['TrustServerCertificate'] = $true
        $cs = $b.ConnectionString
    }
    $c = New-Object System.Data.SqlClient.SqlConnection $cs
    $c.add_InfoMessage({ param($s, $e) Write-Host "      $($e.Message)" -ForegroundColor DarkGray })
    $c.Open()
    return $c
}

function Get-Scalar($conn, [string]$sql) {
    $cmd = $conn.CreateCommand(); $cmd.CommandTimeout = 0; $cmd.CommandText = $sql
    return $cmd.ExecuteScalar()
}

function Get-Keys($conn, [string]$sql) {
    $cmd = $conn.CreateCommand(); $cmd.CommandTimeout = 0; $cmd.CommandText = $sql
    $r = $cmd.ExecuteReader(); $keys = @{}
    while ($r.Read()) { $keys[$r.GetString(0)] = $true }
    $r.Close(); return $keys
}

function Invoke-Batches($conn, [string]$sql, [string]$label) {
    $batches = @([regex]::Split($sql, '(?im)^[ \t]*GO[ \t]*;?[ \t]*$') | Where-Object { $_.Trim() })
    $i = 0
    foreach ($batch in $batches) {
        $i++
        $cmd = $conn.CreateCommand(); $cmd.CommandTimeout = 0; $cmd.CommandText = $batch
        try { [void]$cmd.ExecuteNonQuery() }
        catch {
            $err = $_.Exception; while ($err.InnerException) { $err = $err.InnerException }
            try { $rb = $conn.CreateCommand(); $rb.CommandText = 'IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;'; [void]$rb.ExecuteNonQuery() } catch {}
            throw "FAILED [$label] batch $i of $($batches.Count): $($err.Message)"
        }
    }
}

# --- Split the EF setup script so the Employees/Permissions modules run between the two parts.
$setupText = [IO.File]::ReadAllText($Setup)
$marker = $setupText.IndexOf("WHERE [MigrationId] = N'$SplitMigration'")
if ($marker -lt 0) { throw "Split point $SplitMigration not found in $Setup" }
$cut = $setupText.LastIndexOf('IF NOT EXISTS', $marker)

# Each EF operation block runs on its own: "already exists / does not exist" errors are skipped, anything else stops.
# This builds a fresh database and completes a partial one (tables present, history missing or incomplete).
# "Already exists / does not exist" family: skipped silently. Any other error: schema step -> warning + log, data step -> stop.
$SkipErrors = '2714, 2705, 1913, 1779, 1781, 1750, 2627, 2601, 3701, 3727, 3728, 4924, 4902, 15248, 15225, 15335, 207, 208'
$BlockHead = "IF NOT EXISTS \(\s*SELECT \* FROM \[__EFMigrationsHistory\]\s*WHERE \[MigrationId\] = N'"
function Convert-ToAdoptable([string]$text) {
    $text = $text -replace "`r`n", "`n"
    $text = $text -replace '(?m)^(BEGIN TRANSACTION|COMMIT);[ \t]*\n', ''
    # Bug in migration 20261028160000_AddCustomerRequestPhone: the users table is dbo.[User], not dbo.Users.
    $text = $text.Replace('INNER JOIN dbo.Users u ON', 'INNER JOIN dbo.[User] u ON')
    $expected = [regex]::Matches($text, [regex]::Escape("WHERE [MigrationId] = N'")).Count
    $pattern = "(?s)$BlockHead(?<id>[^']+)'\s*\)\s*BEGIN\n(?<body>.*?)\nEND;\n(?=\s*(?:$BlockHead|GO\b|\z))"
    $script:converted = 0
    $text = [regex]::Replace($text, $pattern, {
        param($m)
        $script:converted++
        $id = $m.Groups['id'].Value
        $body = $m.Groups['body'].Value -replace '^(\s*)WITH\b', '$1;WITH'
        # Unguarded data steps of a migration whose schema was already there must not run again (they would overwrite data).
        $isData = $body -match '(?m)^\s*(WITH|UPDATE|DELETE|INSERT INTO)\b' -and $body -notmatch '(?m)^\s*(CREATE|ALTER|DROP)\b' -and
                  $body -notmatch "EXEC\(N'(CREATE|ALTER|DROP)" -and $body -notmatch '__EFMigrationsHistory' -and $body -notmatch 'NOT EXISTS'
        $cond = "NOT EXISTS (SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'$id')"
        if ($isData) { $cond += " AND NOT EXISTS (SELECT 1 FROM #adopted WHERE MigrationId = N'$id')" }
        # Run the block as dynamic SQL so compile-time errors (e.g. duplicate column) are caught by TRY/CATCH too.
        $exec = "        EXEC(N'" + $body.Replace("'", "''") + "');"
        $isDataStep = $body -match '__EFMigrationsHistory' -or ($body -match '(?m)^\s*;?(WITH|UPDATE|DELETE|INSERT INTO)\b' -and
                      $body -notmatch '(?m)^\s*(CREATE|ALTER|DROP)\b' -and $body -notmatch "EXEC\(N'(CREATE|ALTER|DROP)")
        $adopt = "IF NOT EXISTS (SELECT 1 FROM #adopted WHERE MigrationId = N'$id') INSERT INTO #adopted (MigrationId) VALUES (N'$id');"
        $other = if ($isDataStep) { "THROW;" } else {
            "PRINT N'  WARNING, skipped [$id]: ' + ERROR_MESSAGE();`n            INSERT INTO dbo.__RoccoposUpdateLog (MigrationId, ErrorNumber, Message) VALUES (N'$id', ERROR_NUMBER(), LEFT(ERROR_MESSAGE(), 4000));`n            $adopt" }
        "IF $cond`nBEGIN`n    BEGIN TRY`n$exec`n    END TRY`n    BEGIN CATCH`n        IF ERROR_NUMBER() IN ($SkipErrors)`n        BEGIN`n            PRINT N'  exists, skipped [$id]: ' + ERROR_MESSAGE();`n            $adopt`n        END`n        ELSE`n        BEGIN`n            $other`n        END`n    END CATCH`nEND;`n"
    })
    if ($script:converted -ne $expected) { throw "Setup conversion mismatch: $($script:converted) of $expected blocks" }
    return "SET XACT_ABORT OFF;`nIF OBJECT_ID(N'tempdb..#adopted') IS NULL CREATE TABLE #adopted (MigrationId nvarchar(150) NOT NULL PRIMARY KEY);`nIF OBJECT_ID(N'tempdb..#runstart') IS NULL BEGIN CREATE TABLE #runstart (StartedAt datetime2 NOT NULL); INSERT INTO #runstart VALUES (SYSDATETIME()); END;`nIF OBJECT_ID(N'dbo.__RoccoposUpdateLog', N'U') IS NULL CREATE TABLE dbo.__RoccoposUpdateLog (Id int IDENTITY(1,1) NOT NULL PRIMARY KEY, LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME(), MigrationId nvarchar(150) NOT NULL, ErrorNumber int NOT NULL, Message nvarchar(4000) NOT NULL);`nGO`n" + $text.TrimEnd() + "`nGO`n"
}
$SetupParts = @{
    1 = Convert-ToAdoptable $setupText.Substring(0, $cut)
    2 = Convert-ToAdoptable $setupText.Substring($cut)
}
function Get-PartMigrations([string]$text) {
    [regex]::Matches($text, "N'(\d{14}_\w+)'") | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
}

# --- -ExportSsms: build the single SSMS (SQLCMD mode) file from the same $Steps, then stop.
if ($ExportSsms) {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append(@'
/*
    ROCCOPOS full database update for SSMS (generated by Update-RoccoposDatabase.ps1 -ExportSsms; do not edit by hand).
    1) Query > SQLCMD Mode must be ON.
    2) Pick the POS database in the toolbar, then F5.
    Safe to run more than once: every step skips what already exists. Stops at the first error.
    Works on an empty database (builds everything) or a partial one (adds only what is missing).
    Same order as Update-RoccoposDatabase.ps1.
*/
SET NOEXEC OFF;
GO
:setvar __IsSqlCmdEnabled "True"
GO
IF N'$(__IsSqlCmdEnabled)' NOT LIKE N'True'
BEGIN
    PRINT N'Enable SQLCMD mode first: Query > SQLCMD Mode. Nothing was executed.';
    SET NOEXEC ON;
END
GO
:on error exit
GO

'@)
    foreach ($step in $Steps) {
        if ($step.Setup) { $text = $SetupParts[$step.Setup] }
        else {
            $path = Join-Path $Repo $step.File
            if (-not (Test-Path $path)) { throw "Missing file: $path" }
            $text = [IO.File]::ReadAllText($path)
        }
        $text = ($text -replace "`r`n", "`n").TrimEnd()
        $n = 0
        foreach ($line in $text.Split("`n")) {
            $n++
            if ($line -match '\$\(' -or $line -match '^\s*(:|!!)') { throw "SQLCMD conflict in $($step.Name) line ${n}: $line" }
        }
        [void]$sb.Append("`n/* ==================== $($step.Name) ==================== */`nPRINT N'=== $($step.Name) ===';`nGO`n$text`nGO`n")
    }
    [void]$sb.Append("`nPRINT N'=== DONE: all steps applied ===';`nGO`nIF OBJECT_ID(N'tempdb..#runstart') IS NOT NULL`n    SELECT MigrationId, ErrorNumber, Message, LoggedAt AS WarningsToReview FROM dbo.__RoccoposUpdateLog WHERE LoggedAt >= (SELECT MIN(StartedAt) FROM #runstart) ORDER BY Id;`nGO`n")
    $outFile = Join-Path $PSScriptRoot 'ROCCOPOS-Full-Update-SSMS.sql'
    $content = ($sb.ToString() -replace "`r`n", "`n") -replace "`n", "`r`n"
    [IO.File]::WriteAllText($outFile, $content, (New-Object System.Text.UTF8Encoding $true))
    Write-Host "Written: $outFile" -ForegroundColor Green
    return
}

if ($ConnectionString) {
    $probe = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $ConnectionString
    Write-Host "ROCCOPOS database update -> $($probe['Data Source']) / $($probe['Initial Catalog'])" -ForegroundColor Cyan
    Write-Host 'Connection string mode: no database create and no backup. Back up from the hosting panel first.' -ForegroundColor Yellow
}
else {
    Write-Host "ROCCOPOS database update -> $Server / $Database" -ForegroundColor Cyan

    # --- Create the database or back it up.
    $master = New-Connection 'master'
    $dbExists = [int](Get-Scalar $master "SELECT COUNT(*) FROM sys.databases WHERE name = N'$($Database.Replace("'", "''"))'")
    $qDb = '[' + $Database.Replace(']', ']]') + ']'
    if (-not $dbExists) {
        if ($ListOnly) {
            Write-Host 'Database does not exist: every step below will run.' -ForegroundColor Yellow
            $Steps | ForEach-Object { Write-Host "  - $($_.Name)" }
            $master.Close(); return
        }
        Invoke-Batches $master "CREATE DATABASE $qDb;" 'CREATE DATABASE'
        Write-Host "Created new database $Database" -ForegroundColor Green
    }
    elseif (-not $NoBackup -and -not $ListOnly) {
        $bak = "{0}_before_update_{1:yyyyMMdd_hhmmsstt}.bak" -f $Database, (Get-Date)
        Invoke-Batches $master "BACKUP DATABASE $qDb TO DISK = N'$bak' WITH COPY_ONLY, INIT;" 'BACKUP'
        Write-Host "Backup written to the server's default backup folder: $bak" -ForegroundColor Green
    }
    $master.Close()
}

$conn = New-Connection $Database
$RunStart = Get-Scalar $conn 'SELECT SYSDATETIME()'

$hasScriptHistory = [int](Get-Scalar $conn "SELECT CASE WHEN OBJECT_ID(N'dbo.__RoccoposScriptHistory', N'U') IS NULL THEN 0 ELSE 1 END")
if (-not $ListOnly -and -not $hasScriptHistory) {
    Invoke-Batches $conn @"
CREATE TABLE dbo.__RoccoposScriptHistory (
    ScriptName nvarchar(200) NOT NULL CONSTRAINT PK___RoccoposScriptHistory PRIMARY KEY,
    Sha256     char(64)      NOT NULL,
    AppliedAt  datetime2     NOT NULL CONSTRAINT DF___RoccoposScriptHistory_AppliedAt DEFAULT SYSDATETIME()
);
"@ 'script history table'
    $hasScriptHistory = 1
}

$applied = 0; $skipped = 0; $todo = 0
foreach ($step in $Steps) {
    if ($step.Setup) {
        $efApplied = @{}
        if ([int](Get-Scalar $conn "SELECT CASE WHEN OBJECT_ID(N'dbo.__EFMigrationsHistory') IS NULL THEN 0 ELSE 1 END")) {
            $efApplied = Get-Keys $conn 'SELECT MigrationId FROM dbo.__EFMigrationsHistory'
        }
        $pending = @(Get-PartMigrations $SetupParts[$step.Setup] | Where-Object { -not $efApplied.ContainsKey($_) })
        if ($pending.Count -eq 0) { Write-Host "  [skip] $($step.Name) (all migrations applied)" -ForegroundColor DarkGray; $skipped++; continue }
        if ($ListOnly) {
            Write-Host "  [todo] $($step.Name): $($pending.Count) migration(s)" -ForegroundColor Yellow
            $pending | ForEach-Object { Write-Host "         $_" }
            $todo++; continue
        }
        Write-Host "  [run ] $($step.Name): $($pending.Count) migration(s)" -ForegroundColor Cyan
        Invoke-Batches $conn $SetupParts[$step.Setup] $step.Name
        $applied++; continue
    }

    $path = Join-Path $Repo $step.File
    if (-not (Test-Path $path)) { throw "Missing file: $path" }
    $hash = (Get-FileHash $path -Algorithm SHA256).Hash
    $prev = $null
    if ($hasScriptHistory) { $prev = Get-Scalar $conn "SELECT Sha256 FROM dbo.__RoccoposScriptHistory WHERE ScriptName = N'$($step.Name)'" }
    if ($prev -is [DBNull]) { $prev = $null }
    if ($prev -eq $hash -and -not $Force) { Write-Host "  [skip] $($step.Name)" -ForegroundColor DarkGray; $skipped++; continue }
    $why = if ($prev -and $prev -ne $hash) { ' (file changed)' } else { '' }
    if ($ListOnly) { Write-Host "  [todo] $($step.Name)$why" -ForegroundColor Yellow; $todo++; continue }

    Write-Host "  [run ] $($step.Name)$why" -ForegroundColor Cyan
    Invoke-Batches $conn ([IO.File]::ReadAllText($path)) $step.Name
    Invoke-Batches $conn @"
MERGE dbo.__RoccoposScriptHistory AS t
USING (SELECT N'$($step.Name)' AS ScriptName, '$hash' AS Sha256) AS s ON t.ScriptName = s.ScriptName
WHEN MATCHED THEN UPDATE SET Sha256 = s.Sha256, AppliedAt = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT (ScriptName, Sha256) VALUES (s.ScriptName, s.Sha256);
"@ "record $($step.Name)"
    $applied++
}

if (-not $ListOnly -and [int](Get-Scalar $conn "SELECT CASE WHEN OBJECT_ID(N'dbo.__RoccoposUpdateLog', N'U') IS NULL THEN 0 ELSE 1 END")) {
    $cmd = $conn.CreateCommand()
    $cmd.CommandText = "SELECT MigrationId, ErrorNumber, Message FROM dbo.__RoccoposUpdateLog WHERE LoggedAt >= @start ORDER BY Id"
    [void]$cmd.Parameters.AddWithValue('@start', $RunStart)
    $r = $cmd.ExecuteReader(); $w = 0
    while ($r.Read()) { $w++; Write-Host ("  WARNING [{0}] {1}: {2}" -f $r[0], $r[1], $r[2]) -ForegroundColor Yellow }
    $r.Close()
    if ($w) { Write-Host "$w warning(s) to review (also in dbo.__RoccoposUpdateLog)." -ForegroundColor Yellow }
}
$conn.Close()
if ($ListOnly) { Write-Host ("List only. To do: {0}, already applied: {1}" -f $todo, $skipped) -ForegroundColor Green }
else { Write-Host ("Done. Applied: {0}, skipped: {1}" -f $applied, $skipped) -ForegroundColor Green }
