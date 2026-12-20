using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Domain.Delegates.DTOs
{
    public class DelegateReadDto : IBaseDto, IDelegateCapabilities
    {
        public int Id { get; set; }
        public int? UserId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string? AlternatePhoneNumber { get; set; }
        public DelegateStatus Status { get; set; }
        public DelegateType DelegateType { get; set; }
        public int? RegionId { get; set; }
        public List<int> RegionIds { get; set; } = new();
        public string? AreaName { get; set; }
        public DateTime? HireDate { get; set; }
        public string? Notes { get; set; }
        public int? CreatedBy { get; set; }
        public int? ModifiedBy { get; set; }
        public bool IsDeleted { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime UpdatedDate { get; set; }
        public string? UserName { get; set; }
        public int InvoiceCount { get; set; }
        public decimal TotalSales { get; set; }

        public int? EmployeeId { get; set; }
        public bool IsExternal { get; set; }
        public int? ExternalPartyId { get; set; }
        public int? ProfileId { get; set; }
        public bool CanPreSell { get; set; }
        public bool CanVanSell { get; set; }
        public bool CanDeliver { get; set; }
        public bool CanCollect { get; set; }
        public bool CanReturn { get; set; }
        public bool CanAddCustomers { get; set; }
        public int? VanWarehouseId { get; set; }
        public string? VehiclePlate { get; set; }
        public decimal? MaxDiscountPercent { get; set; }
        public decimal? CashCustodyLimit { get; set; }
        public int? CommissionPlanId { get; set; }
        public string? CommissionPlanName { get; set; }

        public string? EmployeeName { get; set; }
        public string? RegionName { get; set; }
        public string? ProfileName { get; set; }
        public string? VanWarehouseName { get; set; }
        public string? ExternalPartyName { get; set; }
        public int CustomerCount { get; set; }

        public string CapabilitiesText => DelegateCapabilities.ToArabicText(this);
        public string StatusText => Status switch
        {
            DelegateStatus.Active => "نشط",
            DelegateStatus.Inactive => "غير نشط",
            DelegateStatus.Suspended => "موقوف",
            _ => Status.ToString()
        };
        public string LinkedToText => IsExternal
            ? $"جهة خارجية: {ExternalPartyName ?? "—"}"
            : EmployeeName ?? "—";
    }
}
