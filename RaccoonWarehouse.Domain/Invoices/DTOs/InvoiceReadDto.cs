using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Cashiers;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Domain.Vouchers.DTOs;

namespace RaccoonWarehouse.Domain.Invoices.DTOs
{
    public class InvoiceReadDto : IBaseDto
    {
        public int Id { get; set; }
        public string InvoiceNumber { get; set; }
        public string? FalconInvoiceNumber { get; set; }
        public string? OriginalInvoiceId { get; set; }

        public InvoiceType InvoiceType { get; set; }
        public PaymentType? PaymentType { get; set; }
        public int? CasherId { get; set; }
        public int? SupplierId { get; set; }
        public int? CustomerId { get; set; }
        public UserReadDto? User { get; set; }
        public UserReadDto? Customer { get; set; }
        public UserReadDto? Supplier { get; set; }
        public string PartyName => Customer?.Name ?? Supplier?.Name ?? "-";
        public int? DelegateId { get; set; }
        public string? DelegateName { get; set; }
        public int? VoucherId { get; set; }

        public Vouchers.DTOs.VoucherReadDto? Voucher { get; set; }

        public CashierSessionReadDto? CashierSession { get; set; }
        public int? CashierSessionId { get; set; }
        public decimal TotalAmount { get; set; }
        public string? Notes { get; set; }
        public ICollection<InvoiceLineReadDto>? InvoiceLines { get; set; } = new List<InvoiceLineReadDto>();
        public ICollection<InvoicePaymentReadDto>? Payments { get; set; } = new List<InvoicePaymentReadDto>();
        public ICollection<CheckReadDto>? Checks { get; set; } = new List<CheckReadDto>();
        public DateTime CreatedDate { get; set; }
        public DateTime UpdatedDate { get; set; }


        // POS addons
        public InvoiceStatus? Status { get; set; }
        public bool? IsPOS { get; set; }
        public DateTime? OpenedAt { get; set; }
        public DateTime? ClosedAt { get; set; }
        public string? HeldColor { get; set; }
        public decimal? DiscountAmount { get; set; }
        public bool CostPriceIncludesTax { get; set; } = true;
        public decimal SubTotal { get; set; }          // مجموع السطور قبل الخصم/الضريبة
        public decimal TotalTax { get; set; }          // إجمالي الضريبة
        public decimal? NetTotal => SubTotal - DiscountAmount + TotalTax; // optional (computed)
        public decimal TotalCOGS { get; set; }          // مجموع تكلفة السطور
        public decimal GrossProfit { get; set; }        // (SubTotal - Discount) - TotalCOGS
        public decimal NetSales { get; set; }
        public JordanEInvoiceStatus JordanEInvoiceStatus { get; set; }
        public string? JordanEInvoiceReference { get; set; }
        public string? JordanEInvoiceUuid { get; set; }
        public string? JordanEInvoiceQr { get; set; }
        public string? JordanEInvoiceResponse { get; set; }
        public DateTime? JordanEInvoiceSubmittedAtUtc { get; set; }
        public DateTime? JordanEInvoiceLastAttemptAtUtc { get; set; }
        public int JordanEInvoiceAttemptCount { get; set; }
        public string? SupplierJoFotaraNumber { get; set; }
        public string? SupplierJoFotaraUuid { get; set; }
        public string? SupplierJoFotaraQr { get; set; }
    }
}
