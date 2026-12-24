/*
    Stock lots left on an old unit factor.

    Cause: a unit's "quantity per unit" was changed after stock was received. The lots kept the
    old factor, so their base quantity is on the old scale while later sales were deducted on the
    new one. The item card (quantity) and the POS (base quantity) then show different balances.

    What this script does, for every lot whose factor differs from its unit's current factor:
    - Rebuilds the remaining units from the lot's own movements, each movement read with the
      factor it was saved with:  units = SUM(BaseQuantity / QuantityPerUnitSnapshot).
    - Writes RemainingQuantity = units, RemainingBaseQuantity = units * current factor,
      BaseQuantity = Quantity * current factor, QuantityPerUnitSnapshot = current factor.
    - Closes an active lot that turns out to be empty.
    - Recalculates the stock summary (Stock.Quantity) and the POS catalog stock of the affected items.

    Lots it does NOT change (listed in the second result as "Skipped"):
    - a lot with a movement saved in another unit of the item,
    - a lot whose incoming movements do not add up to its original quantity,
    - a closed or replaced lot that still holds a balance.
    Old movements (StockTransaction) are never changed.

    HOW TO RUN
    1. Take a backup.
    2. Run as is (@Apply = 0): nothing is saved; review the "Before / After" result.
    3. Set @Apply = 1 and run again to save.
    Safe to run more than once: a corrected lot no longer matches the filter.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply bit = 0;
DECLARE @Now datetime2 = SYSDATETIME();

IF OBJECT_ID(N'tempdb..#LotFix') IS NOT NULL DROP TABLE #LotFix;

SELECT
    l.Id AS LotId,
    l.ProductId,
    l.ProductUnitId,
    l.Status,
    l.Quantity AS OriginalQuantity,
    l.RemainingQuantity AS OldRemainingQuantity,
    l.RemainingBaseQuantity AS OldRemainingBaseQuantity,
    l.QuantityPerUnitSnapshot AS OldFactor,
    u.QuantityPerUnit AS NewFactor,
    ISNULL(m.MovementUnits, 0) AS MovementUnits,
    ISNULL(m.IncomingUnits, 0) AS IncomingUnits,
    ISNULL(m.OtherUnitMovements, 0) AS OtherUnitMovements,
    CAST(NULL AS decimal(18,6)) AS NewRemainingQuantity,
    CAST(NULL AS nvarchar(200)) AS SkipReason
INTO #LotFix
FROM dbo.StockLot l
JOIN dbo.ProductUnit u ON u.Id = l.ProductUnitId
OUTER APPLY (
    SELECT
        SUM(t.BaseQuantity / NULLIF(t.QuantityPerUnitSnapshot, 0)) AS MovementUnits,
        SUM(CASE WHEN t.BaseQuantity > 0 AND t.TransactionType <> 1
                 THEN t.BaseQuantity / NULLIF(t.QuantityPerUnitSnapshot, 0) ELSE 0 END) AS IncomingUnits,
        SUM(CASE WHEN t.ProductUnitId <> t.LotUnitId THEN 1 ELSE 0 END) AS OtherUnitMovements
    FROM (
        SELECT s.BaseQuantity, s.QuantityPerUnitSnapshot, s.TransactionType, s.ProductUnitId,
               l.ProductUnitId AS LotUnitId
        FROM dbo.StockTransaction s
        WHERE s.StockLotId = l.Id
    ) t
) m
WHERE u.QuantityPerUnit > 0
  AND l.QuantityPerUnitSnapshot > 0
  AND l.QuantityPerUnitSnapshot <> u.QuantityPerUnit;

UPDATE #LotFix
SET NewRemainingQuantity = CASE WHEN MovementUnits > 0 THEN ROUND(MovementUnits, 6) ELSE 0 END;

UPDATE #LotFix
SET SkipReason = CASE
        WHEN OtherUnitMovements > 0 THEN N'Has movements in another unit of the item'
        WHEN ABS(IncomingUnits - OriginalQuantity) > 0.001 THEN N'Incoming movements do not match the original quantity'
        WHEN Status <> 1 AND NewRemainingQuantity > 0 THEN N'Closed or replaced lot with a balance'
        ELSE NULL
    END;

-- Result 1: what changes (or would change)
SELECT
    f.LotId, p.Name AS ProductName, f.ProductId,
    f.OldFactor, f.NewFactor,
    f.OriginalQuantity,
    f.OldRemainingQuantity,
    f.OldRemainingBaseQuantity,
    f.NewRemainingQuantity,
    f.NewRemainingQuantity * f.NewFactor AS NewRemainingBaseQuantity,
    CASE WHEN f.MovementUnits < 0 THEN N'Sold more than received: set to 0' ELSE N'' END AS Note
FROM #LotFix f
JOIN dbo.Product p ON p.Id = f.ProductId
WHERE f.SkipReason IS NULL
ORDER BY p.Name, f.LotId;

-- Result 2: lots left for manual review
SELECT f.LotId, p.Name AS ProductName, f.ProductId, f.Status, f.OldFactor, f.NewFactor,
       f.OriginalQuantity, f.IncomingUnits, f.OldRemainingQuantity, f.OldRemainingBaseQuantity, f.SkipReason AS Skipped
FROM #LotFix f
JOIN dbo.Product p ON p.Id = f.ProductId
WHERE f.SkipReason IS NOT NULL
ORDER BY p.Name, f.LotId;

-- Result 3: totals
SELECT
    COUNT(DISTINCT CASE WHEN SkipReason IS NULL THEN ProductId END) AS ProductsToFix,
    SUM(CASE WHEN SkipReason IS NULL THEN 1 ELSE 0 END) AS LotsToFix,
    SUM(CASE WHEN SkipReason IS NOT NULL THEN 1 ELSE 0 END) AS LotsSkipped,
    @Apply AS Applied
FROM #LotFix;

IF @Apply = 1
BEGIN
    BEGIN TRANSACTION;

    UPDATE l
    SET l.RemainingQuantity = f.NewRemainingQuantity,
        l.RemainingBaseQuantity = f.NewRemainingQuantity * f.NewFactor,
        l.BaseQuantity = l.Quantity * f.NewFactor,
        l.QuantityPerUnitSnapshot = f.NewFactor,
        l.Status = CASE WHEN l.Status = 1 AND f.NewRemainingQuantity <= 0 THEN 2 ELSE l.Status END,
        l.ClosedDate = CASE WHEN l.Status = 1 AND f.NewRemainingQuantity <= 0 THEN @Now ELSE l.ClosedDate END,
        l.ClosedReason = CASE WHEN l.Status = 1 AND f.NewRemainingQuantity <= 0
                              THEN N'Batch fully consumed (unit factor correction).' ELSE l.ClosedReason END,
        l.UpdatedDate = @Now
    FROM dbo.StockLot l
    JOIN #LotFix f ON f.LotId = l.Id
    WHERE f.SkipReason IS NULL;

    -- Stock summary: the latest row of each affected item/unit follows its active lots.
    ;WITH Affected AS (
        SELECT DISTINCT ProductId, ProductUnitId FROM #LotFix WHERE SkipReason IS NULL
    ),
    LatestStock AS (
        SELECT s.Id, s.ProductId, s.ProductUnitId,
               ROW_NUMBER() OVER (PARTITION BY s.ProductId, s.ProductUnitId
                                  ORDER BY s.UpdatedDate DESC, s.Id DESC) AS RowNumber
        FROM dbo.Stock s
        JOIN Affected a ON a.ProductId = s.ProductId AND a.ProductUnitId = s.ProductUnitId
    )
    UPDATE s
    SET s.Quantity = ISNULL((
            SELECT SUM(l.RemainingQuantity)
            FROM dbo.StockLot l
            WHERE l.ProductId = s.ProductId AND l.ProductUnitId = s.ProductUnitId
              AND l.Status = 1 AND l.RemainingQuantity > 0), 0),
        s.UpdatedDate = @Now
    FROM dbo.Stock s
    JOIN LatestStock ls ON ls.Id = s.Id AND ls.RowNumber = 1;

    -- POS catalog: the item's stock in each unit = base quantity of its active lots / unit factor.
    IF OBJECT_ID(N'dbo.PosProductCatalogEntry') IS NOT NULL
    BEGIN
        UPDATE c
        SET c.StockQuantity = ISNULL(b.TotalBase, 0) / CASE WHEN c.QuantityPerUnit > 0 THEN c.QuantityPerUnit ELSE 1 END,
            c.AvailableToSale = CASE WHEN ISNULL(b.TotalBase, 0) > 0 THEN 1 ELSE 0 END,
            c.StockStatus = CASE WHEN ISNULL(b.TotalBase, 0) > 0 THEN c.StockStatus ELSE N'OutOfStock' END
        FROM dbo.PosProductCatalogEntry c
        OUTER APPLY (
            SELECT SUM(l.RemainingBaseQuantity) AS TotalBase
            FROM dbo.StockLot l
            WHERE l.ProductId = c.ProductId AND l.Status = 1 AND l.RemainingBaseQuantity > 0
        ) b
        WHERE c.ProductId IN (SELECT ProductId FROM #LotFix WHERE SkipReason IS NULL);
    END;

    COMMIT TRANSACTION;
END;

DROP TABLE #LotFix;
