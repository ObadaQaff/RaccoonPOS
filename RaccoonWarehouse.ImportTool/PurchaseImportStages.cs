namespace RaccoonWarehouse.ImportTool;

internal enum PurchaseImportStage
{
    All,
    Suppliers,
    Units,
    Products,
    Invoices,
    Posting
}

internal static class PurchaseImportStageParser
{
    public static PurchaseImportStage Parse(string value)
        => value.Trim().ToLowerInvariant() switch
        {
            "all" => PurchaseImportStage.All,
            "suppliers" or "supplier" => PurchaseImportStage.Suppliers,
            "units" or "unit" => PurchaseImportStage.Units,
            "products" or "product" => PurchaseImportStage.Products,
            "invoices" or "invoice" => PurchaseImportStage.Invoices,
            "posting" or "stock" or "accounting" => PurchaseImportStage.Posting,
            _ => throw new ArgumentException($"Unknown import stage '{value}'.")
        };
}
