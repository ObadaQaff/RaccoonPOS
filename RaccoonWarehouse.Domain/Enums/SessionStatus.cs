using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.Enums
{
    public enum SessionStatus
    {
        Open = 0,
        Closed = 1,
        Suspended = 2,
        Closing = 3,
        // Left open longer than the forgotten-session limit (16 hours); only a Manager, HR or Admin can close it.
        Forgotten = 4
    }
}
