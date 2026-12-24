namespace RaccoonWarehouse.Domain.Enums;

/// <summary>Who chooses the stock lot when the point of sale adds a product that has several lots.</summary>
public enum PosLotSelectionMode
{
    /// <summary>The lot window appears and the cashier chooses the lot.</summary>
    AskCashier = 0,

    /// <summary>No window; the program takes the lots in the automatic issue order.</summary>
    Automatic = 1
}

public static class PosLotSelectionPolicy
{
    private static volatile PosLotSelectionMode _current = PosLotSelectionMode.AskCashier;

    /// <summary>The saved setting, kept here so the POS needs no database round trip.</summary>
    public static PosLotSelectionMode Current
    {
        get => _current;
        set => _current = value;
    }
}
