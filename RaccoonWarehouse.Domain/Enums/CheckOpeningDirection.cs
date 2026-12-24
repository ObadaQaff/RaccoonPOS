namespace RaccoonWarehouse.Domain.Enums
{
    /// <summary>Side of an opening-balance check: one that existed before the system was started.</summary>
    public enum CheckOpeningDirection
    {
        /// <summary>Received from a customer and still in hand.</summary>
        Received = 1,

        /// <summary>Issued to a supplier and not cashed yet.</summary>
        Issued = 2
    }
}
