using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Cashiers;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Domain.Vouchers.DTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.Invoices.DTOs
{
    public class InvoiceWriteDto : IBaseDto
    {
        public int Id { get; set; }
        public string InvoiceNumber { get; set; }
        public string? FalconInvoiceNumber { get; set; }
        public string? OriginalInvoiceId { get; set; }
        public InvoiceType InvoiceType { get; set; }
        public PaymentType? PaymentType { get; set; }
        public int? CasherId { get; set; }
        public int? SupplierId { get; set; }
        public string? SupplierName { get; set; }
        public int? WarehouseId { get; set; }
        public int? CurrencyId { get; set; }
        public DateTime? DocumentDate { get; set; }
        public DateTime? DueDate { get; set; }
        public int? CustomerId { get; set; }
        public bool IsInsuranceSale { get; set; }
        public int? InsuranceMemberPolicyId { get; set; }
        public int? InsuranceCompanyId { get; set; }
        public int? InsuranceContractId { get; set; }
        public int? InsuranceContractVersionId { get; set; }
        public decimal PatientResponsibility { get; set; }
        public decimal InsuranceResponsibility { get; set; }
        public UserWriteDto? User { get; set; }
        public int? DelegateId { get; set; }
        public string? DelegateName { get; set; }
        public int? VoucherId { get; set; }
        public VoucherWriteDto? Voucher { get; set; }
        public decimal TotalAmount { get; set; }
        public string? Notes { get; set; }
        public ICollection<InvoiceLineWriteDto>? InvoiceLines { get; set; } = new List<InvoiceLineWriteDto>();
        public ICollection<InvoicePaymentWriteDto>? Payments { get; set; } = new List<InvoicePaymentWriteDto>();
        public ICollection<CheckWriteDto>? Checks { get; set; } = new List<CheckWriteDto>();
        public CashierSessionWriteDto? CashierSession { get; set; }
        public int? CashierSessionId { get; set; }
        public int? CreatedBy { get; set; }
        public int? UpdatedBy { get; set; }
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
        public bool DeferAccountingPosting { get; set; }
        public bool AllowMissingPurchaseExpiry { get; set; }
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
