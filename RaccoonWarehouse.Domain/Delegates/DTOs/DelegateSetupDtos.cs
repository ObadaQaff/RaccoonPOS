using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Domain.Delegates.DTOs;

public sealed class SalesRegionDto
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public int DelegateCount { get; set; }
    public int? ParentId { get; set; }            // the zone this region belongs to
    public string? ParentName { get; set; }
    public int ChildCount { get; set; }           // > 0 = this is a zone
    public int CustomerCount { get; set; }
    public bool IsZone => ParentId == null && ChildCount > 0;
    public string KindText => ParentId != null ? "منطقة" : ChildCount > 0 ? "زون" : "منطقة مستقلة";
    public string DisplayName => ParentId != null ? "      ↳ " + Name : Name;
    public override string ToString() => Name;
}

/// <summary>A delegate working on a region, directly or through its zone.</summary>
public sealed class RegionDelegateDto
{
    public int DelegateId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string CapabilitiesText { get; set; } = string.Empty;
    public string SourceText { get; set; } = string.Empty;
}

public sealed class DelegateProfileDto : IDelegateCapabilities
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool CanPreSell { get; set; }
    public bool CanVanSell { get; set; }
    public bool CanDeliver { get; set; }
    public bool CanCollect { get; set; }
    public bool CanReturn { get; set; }
    public bool CanAddCustomers { get; set; }
    public decimal? MaxDiscountPercent { get; set; }
    public decimal? CashCustodyLimit { get; set; }
    public bool IsActive { get; set; } = true;
    public string CapabilitiesText => DelegateCapabilities.ToArabicText(this);
}

public sealed class DelegateCustomerDto
{
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public UserRole Role { get; set; }
    public string? OtherDelegates { get; set; }   // other delegates serving the same customer
    public int VisitDays { get; set; }            // Sun=1 Mon=2 Tue=4 Wed=8 Thu=16 Fri=32 Sat=64
    public int VisitOrder { get; set; }
    public bool IsManual { get; set; } = true;    // false = follows the delegate through a region only
    public int? RegionId { get; set; }            // the customer's own region
    public string? RegionName { get; set; }
    public bool InDelegateRegion { get; set; }    // the customer's region is one of the delegate's regions/zones
    public string SourceText => !IsManual ? "منطقة: " + (RegionName ?? "—")
        : InDelegateRegion ? $"منطقة: {RegionName ?? "—"} (مع خطة زيارة)"
        : "ربط يدوي";
    public string VisitDaysText
    {
        get
        {
            if (VisitDays == 0) return "—";
            string[] names = { "أحد", "إثنين", "ثلاثاء", "أربعاء", "خميس", "جمعة", "سبت" };
            return string.Join("، ", names.Where((_, i) => (VisitDays & (1 << i)) != 0));
        }
    }
    public string RoleText => Role switch
    {
        UserRole.Customer => "عميل",
        UserRole.Pharmacy => "صيدلية",
        UserRole.PharmaceuticalWarehouse => "مستودع",
        UserRole.Doctor => "طبيب",
        _ => Role.ToString()
    };
}

public sealed class DelegateLookupDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public DelegateStatus Status { get; set; }
    public string Display => Status == DelegateStatus.Active ? $"{FullName} ({Code})" : $"{FullName} ({Code}) - غير نشط";
    public override string ToString() => Display;
}

public enum DelegateOrderApprovalMode { Manual = 1, AutoWithinLimits = 2 }

public sealed class DelegateSystemSettings
{
    public bool Enabled { get; set; }
    public bool AllowPreSale { get; set; } = true;
    public bool AllowVanSale { get; set; } = true;
    public DelegateOrderApprovalMode OrderApprovalMode { get; set; } = DelegateOrderApprovalMode.Manual;
    public decimal DefaultMaxDiscountPercent { get; set; }
    public decimal DefaultCashCustodyLimit { get; set; }
}
