using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Warehouses;

namespace RaccoonWarehouse.Domain.Delegates
{
    public class Delegate : BaseEntity, ISoftDelete, IDelegateCapabilities
    {
        public int? UserId { get; set; }
        public User? User { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string? AlternatePhoneNumber { get; set; }
        public DelegateStatus Status { get; set; } = DelegateStatus.Active;
        public DelegateType DelegateType { get; set; } = DelegateType.General;
        public int? RegionId { get; set; }                 // main region; the full list is in Regions
        public string? AreaName { get; set; }              // names of all the regions, for display
        public DateTime? HireDate { get; set; }
        public string? Notes { get; set; }
        public int? CreatedBy { get; set; }
        public int? ModifiedBy { get; set; }
        public bool IsDeleted { get; set; }
        public SalesRegion? Region { get; set; }

        public int? EmployeeId { get; set; }
        public Employee? Employee { get; set; }
        public bool IsExternal { get; set; }
        public int? ExternalPartyId { get; set; }          // customer/supplier account of an external delegate
        public User? ExternalParty { get; set; }
        public int? ProfileId { get; set; }                // template last applied (for reference only)
        public DelegateProfile? Profile { get; set; }

        public bool CanPreSell { get; set; }
        public bool CanVanSell { get; set; }
        public bool CanDeliver { get; set; }
        public bool CanCollect { get; set; }
        public bool CanReturn { get; set; }
        public bool CanAddCustomers { get; set; }

        public int? VanWarehouseId { get; set; }           // optional; may be shared by a driver and a salesman
        public Warehouse? VanWarehouse { get; set; }
        public string? VehiclePlate { get; set; }

        public decimal? MaxDiscountPercent { get; set; }   // null = system default
        public decimal? CashCustodyLimit { get; set; }     // null = system default
        public int? CommissionPlanId { get; set; }
        public DelegateCommissionPlan? CommissionPlan { get; set; }

        public ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();
        public ICollection<DelegateCustomer> Customers { get; set; } = new List<DelegateCustomer>();
        public ICollection<DelegateRegion> Regions { get; set; } = new List<DelegateRegion>();
    }
}
