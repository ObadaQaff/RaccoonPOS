# POS Retail Sales Rules

## Purpose

This document describes the rules that must be preserved when changing the
ROCCOPOS retail POS flow.

## Product lookup

- A barcode scan must resolve an exact product or product-unit barcode.
- An unknown barcode is not silently mapped to another product.
- The POS asks whether the user wants to create the missing product.
- A product without a defined sale unit or without available stock cannot be
  added to a sale.

## Quantities and units

- An integer quantity means complete sale units.
- `QuantityPerUnit` converts sale units to base stock quantity:

  `BaseQuantity = Quantity * QuantityPerUnit`

- A fractional input represents pieces inside the selected sale unit. The
  fractional digits represent the piece count: `0.4` means 4 pieces and
  `0.001` means 1 piece.
- When the number of pieces reaches a complete unit, the POS automatically
  converts it into complete units plus a remainder. For a unit containing four
  pieces:

  - `0.4` becomes `1` complete unit.
  - `0.9` becomes `2` complete units plus `0.001` (one remaining piece).

- A mixed quantity remains one normalized invoice row using the notation
  `completeUnits.remainderPieces`: for a four-piece unit, `0.9` becomes
  `2.001`; for a two-piece unit, `0.003` becomes `1.001`.
- The mixed row uses the complete-unit price for its complete units and the
  fractional price for its remaining pieces. The persisted `UnitPrice` is an
  equivalent value only so existing invoice formulas remain correct; it must
  never be reused as the normal package price for another barcode addition.

## Pricing

- Normal sale price priority is the applicable stock-lot sale price, then the
  product-unit sale price, then the product default sale price.
- Complete units use their normal package/unit sale price.
- Remaining pieces use `FractionalSalePrice`.
- Costs follow the same split: complete units use the normal unit cost and
  remaining pieces use `FractionalSaleCost`.
- A new barcode scan must merge only with a normal complete-unit row. It must
  not merge into a row marked `PartialSaleResolved`.

## Stock and checkout

- Stock validation is authoritative at checkout and uses FEFO allocation.
- Outgoing sale movements subtract both the sale-unit quantity and the
  calculated base quantity.
- Invoice save, stock movement posting, and financial posting are part of the
  same checkout transaction. A failed step must roll the operation back.

## AI change-safety rules

Before changing POS behavior, preserve these invariants:

1. Never interpret a partial equivalent price as a normal package price.
2. Never merge complete-unit and partial-piece rows.
3. Always calculate and persist base quantity.
4. Always revalidate stock during checkout, even when the POS catalog has a
   cached snapshot.
5. Keep barcode lookup exact; never fall back to the first broad search hit.
