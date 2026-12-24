using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Cashiers;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.Vouchers.DTOs
{
    public class VoucherWriteDto: IBaseDto
    {
        public int Id { get; set; }
        public string? VoucherNumber { get; set; }
        public VoucherType VoucherType { get; set; }
        public string? ReasonCode { get; set; }
        public decimal Amount { get; set; }
        public PaymentType PaymentType { get; set; }
        public int? CasherId { get; set; }
        public int? WarehouseId { get; set; }
        public int? CustomerId { get; set; }
        public int? SupplierId { get; set; }
        /// <summary>Not stored. When set, the voucher entry posts against this account instead of the one the reason implies.</summary>
        public int? CounterpartAccountId { get; set; }
        /// <summary>Not stored. When set, the money side of the voucher entry posts here instead of the payment method's account.</summary>
        public int? SettlementAccountId { get; set; }
        public string? Notes { get; set; }
        public ICollection<CheckWriteDto>? Checks { get; set; } = new List<CheckWriteDto>();
        public CashierSessionWriteDto? CashierSession { get; set; }
        public int? CashierSessionId { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime UpdatedDate { get; set; }
    }
}
