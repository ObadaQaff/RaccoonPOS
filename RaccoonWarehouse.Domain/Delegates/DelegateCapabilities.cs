using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Domain.Delegates;

/// <summary>What a delegate may do in the field. Any combination is allowed.</summary>
public interface IDelegateCapabilities
{
    bool CanPreSell { get; set; }
    bool CanVanSell { get; set; }
    bool CanDeliver { get; set; }
    bool CanCollect { get; set; }
    bool CanReturn { get; set; }
    bool CanAddCustomers { get; set; }
}

public static class DelegateCapabilities
{
    public static bool HasAny(IDelegateCapabilities c) =>
        c.CanPreSell || c.CanVanSell || c.CanDeliver || c.CanCollect || c.CanReturn || c.CanAddCustomers;

    public static void Copy(IDelegateCapabilities from, IDelegateCapabilities to)
    {
        to.CanPreSell = from.CanPreSell;
        to.CanVanSell = from.CanVanSell;
        to.CanDeliver = from.CanDeliver;
        to.CanCollect = from.CanCollect;
        to.CanReturn = from.CanReturn;
        to.CanAddCustomers = from.CanAddCustomers;
    }

    /// <summary>Keeps the legacy DelegateType column meaningful for old filters and reports.</summary>
    public static DelegateType PrimaryType(IDelegateCapabilities c)
    {
        if (c.CanVanSell) return DelegateType.OutdoorSales;
        if (c.CanPreSell) return DelegateType.Sales;
        if (c.CanDeliver) return DelegateType.Delivery;
        if (c.CanCollect) return DelegateType.Collection;
        return DelegateType.General;
    }

    public static string ToArabicText(IDelegateCapabilities c)
    {
        var parts = new List<string>();
        if (c.CanPreSell) parts.Add("طلبيات");
        if (c.CanVanSell) parts.Add("بيع سيارة");
        if (c.CanDeliver) parts.Add("توصيل");
        if (c.CanCollect) parts.Add("تحصيل");
        if (c.CanReturn) parts.Add("مرتجعات");
        if (c.CanAddCustomers) parts.Add("عملاء جدد");
        return parts.Count == 0 ? "—" : string.Join("، ", parts);
    }
}
