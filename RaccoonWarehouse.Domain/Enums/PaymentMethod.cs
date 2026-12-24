using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.Enums
{
    public enum PaymentMethod
    {
        Cash = 1,
        Visa = 2,
        Master = 3,
        BankTransfer = 4,
        Credit = 5,
        Check = 6,
        MobilePayment = 7
    }
}
