using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.StockDocuments;
using RaccoonWarehouse.Domain.Vouchers;
using RaccoonWarehouse.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.Checks
{
    public class Check : BaseEntity
    {
        public string CheckNumber { get; set; }
        public string BankName { get; set; }
        public DateTime DueDate { get; set; }
        public decimal Amount { get; set; }
        public CheckStatus Status { get; set; } = CheckStatus.Pending;
        public string? Notes { get; set; }
        public int? VoucherId { get; set; }
        public Voucher? Voucher { get; set; }
        public int? InvoiceId { get; set; }
        public Invoice? Invoice { get; set; }
        public int? StockDocumentId { get; set; }
        public StockDocument? StockDocument { get; set; }

        /// <summary>Set only for an opening-balance check (no source document). Null = a normal check.</summary>
        public CheckOpeningDirection? OpeningDirection { get; set; }

        /// <summary>Customer (received) or supplier (issued) of an opening-balance check.</summary>
        public int? OpeningPartyUserId { get; set; }
    }

}
