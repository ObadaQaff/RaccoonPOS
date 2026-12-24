using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Users.DTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.Cashiers.DTOs
{
    public class CashierSessionReadDto : IBaseDto
    {
        public int Id { get; set; }
        public int CashierId { get; set; }
        public UserReadDto Cashier { get; set; } = null!;
        public string? CashierName {get;set;}
        public int? EmployeeId { get; set; }
        public string? EmployeeName { get; set; }
        public DateTime OpenedAt { get; set; }
        public DateTime? ClosedAt { get; set; }
        public decimal StatrBalance { get; set; }
        public decimal EndingBalance { get; set; }
        public decimal CurrentNet { get; set; }
        public decimal? ExpectedClosingBalance { get; set; }
        public decimal? DifferenceAmount { get; set; }
        public decimal? ExpectedVisa { get; set; }
        public decimal? CountedVisa { get; set; }
        public decimal? VisaDifference { get; set; }
        public string? ClosingNotes { get; set; }
        public int? ClosedBy { get; set; }
        public DateTime? SettlementCalculatedAt { get; set; }
        public decimal? SettlementCountedCash { get; set; }
        public decimal? SettlementCountedVisa { get; set; }
        public decimal? SettlementExpectedCash { get; set; }
        public decimal? SettlementExpectedVisa { get; set; }
        public decimal? SettlementCashDifference { get; set; }
        public decimal? SettlementVisaDifference { get; set; }
        public bool SettlementLocked { get; set; }
        public SessionStatus Status { get; set; }
        // Open/Closing longer than the forgotten limit, or already marked Forgotten (filled by the session search).
        public bool IsForgotten { get; set; }
        // Closed administratively and the cash/visa count was not entered yet (filled by the session search).
        public bool NeedsLateCount { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime UpdatedDate { get; set; }
    }
}
