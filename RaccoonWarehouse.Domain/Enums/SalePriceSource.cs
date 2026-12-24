namespace RaccoonWarehouse.Domain.Enums;

/// <summary>Where the point of sale takes the sale price of a whole unit from.</summary>
public enum SalePriceSource
{
    /// <summary>The price stored on the stock lot; the product card price when the lot has none.</summary>
    StockLot = 0,

    /// <summary>The unit price on the product card, whatever lot is sold.</summary>
    ProductCard = 1
}

public static class SalePricePolicy
{
    private static volatile SalePriceSource _current = SalePriceSource.StockLot;

    /// <summary>The saved setting, kept here so pricing code needs no database round trip.</summary>
    public static SalePriceSource Current
    {
        get => _current;
        set => _current = value;
    }

    /// <summary>Chooses between a lot (stock) price and the product card price.</summary>
    public static decimal Pick(decimal stockPrice, decimal cardPrice)
    {
        if (_current == SalePriceSource.ProductCard && cardPrice > 0m)
            return cardPrice;

        return stockPrice > 0m ? stockPrice : cardPrice;
    }
}
