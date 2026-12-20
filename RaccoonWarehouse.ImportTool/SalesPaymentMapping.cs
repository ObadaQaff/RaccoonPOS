using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.ImportTool;

internal static class SalesPaymentMapping
{
    public static PaymentType FromOraclePayMode(int? payMode) => payMode switch
    {
        0 => PaymentType.Cash,
        2 => PaymentType.Visa,
        1 => PaymentType.Credit,
        _ => throw new InvalidDataException(
            $"Unsupported Oracle S_INVOICES.PAYMODE '{payMode?.ToString() ?? "NULL"}'.")
    };
}
