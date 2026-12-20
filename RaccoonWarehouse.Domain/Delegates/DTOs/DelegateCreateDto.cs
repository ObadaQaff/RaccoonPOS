using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Domain.Delegates.DTOs
{
    public class DelegateCreateDto : IBaseDto, IDelegateCapabilities
    {
        public int Id { get; set; }
        public int? UserId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string? AlternatePhoneNumber { get; set; }
        public DelegateStatus Status { get; set; } = DelegateStatus.Active;
        public DelegateType DelegateType { get; set; } = DelegateType.General;
        public int? RegionId { get; set; }
        /// <summary>All regions/zones of the delegate. Null = not sent (existing links are kept; RegionId is used on create).</summary>
        public List<int>? RegionIds { get; set; }
        public string? AreaName { get; set; }
        public DateTime? HireDate { get; set; }
        public string? Notes { get; set; }
        public int? CreatedBy { get; set; }
        public int? ModifiedBy { get; set; }
        public bool IsDeleted { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime UpdatedDate { get; set; }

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
    }
}
