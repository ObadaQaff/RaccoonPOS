-- Oracle SQL*Plus 12.2+ / SMART. Start with NLS_LANG=.AL32UTF8.
-- Save this ASCII script in C:\Export. The CSV contains Unicode data.
SET ECHO OFF
SET VERIFY OFF
SET FEEDBACK OFF
SET HEADING ON
SET TERMOUT ON
SET DEFINE ON
SET TRIMSPOOL ON
SET TAB OFF
SET LINESIZE 240
SET PAGESIZE 100
WHENEVER SQLERROR EXIT FAILURE ROLLBACK
WHENEVER OSERROR EXIT FAILURE ROLLBACK
ALTER SESSION SET NLS_NUMERIC_CHARACTERS = '.,';
ALTER SESSION SET NLS_CALENDAR = 'GREGORIAN';
SET TRANSACTION READ ONLY;

PROMPT This export includes every header in SMART.S_INVOICES and its SALE lines.
SELECT COUNT(*) AS invoices,
       TO_CHAR(MIN(invoicedate),'YYYY-MM-DD') AS first_day,
       TO_CHAR(MAX(invoicedate),'YYYY-MM-DD') AS last_day
FROM smart.s_invoices;
PROMPT Expected CSV rows (one row per invoice line)
SELECT COUNT(*) AS csv_rows
FROM smart.s_invoices h
JOIN smart.sale d ON d.invoiceorders=h.orders;

SET MARKUP CSV ON DELIMITER , QUOTE ON
SET TERMOUT OFF
SPOOL C:\Export\sales_invoices_regular.csv REPLACE
SELECT h.orders AS invoice_key, h.invoiceno AS invoice_no,
       TO_CHAR(h.invoicedate,'YYYY-MM-DD HH24:MI:SS') AS invoice_datetime,
       TO_CHAR(h.invoicedate,'DD FMMonth YYYY','NLS_DATE_LANGUAGE=ARABIC') AS invoice_date_ar,
       h.invtime AS invoice_time_raw,
       TO_CHAR(h.datetimestamp,'YYYY-MM-DD HH24:MI:SS') AS recorded_at,
       TO_CHAR(h.lastupdate,'YYYY-MM-DD HH24:MI:SS') AS updated_at,
       h.branch, h.workbranch, h.accountorders AS account_id,
       h.accountsname AS account_name, h.userorders AS user_id,
       h.inventoryorders1 AS invoice_inventory_id,
       h.invoicemode, h.accounttype, h.inspaymode, h.paymode AS payment_method_code,
       h.cashorders AS cash_account_id, h.visaorders AS visa_id,
       h.total AS invoice_total, h.discount AS invoice_discount_raw,
       h.discountamount AS invoice_discount_amount, h.discount2 AS invoice_discount_2,
       h.nettax AS invoice_tax, h.nettotal AS invoice_net_total,
       h.paid AS paid_amount, h.cashamount AS cash_amount, h.rest AS rest_raw,
       h.totalqty AS invoice_total_qty, h.notes AS invoice_notes,
       d.orders AS line_key, d.orderno AS line_no, d.itemorders AS item_id,
       d.code AS line_code, i.code AS catalog_code, i.itemname AS product_name,
       COALESCE(TRIM(d.code),TRIM(i.code)) AS barcode,
       (SELECT LISTAGG(b.itemcode,' | ') WITHIN GROUP (ORDER BY b.itemcode)
        FROM (SELECT DISTINCT itemorders, TRIM(itemcode) AS itemcode
              FROM smart.itemcode WHERE TRIM(itemcode) IS NOT NULL) b
        WHERE b.itemorders=d.itemorders) AS catalog_barcodes,
       d.qty, d.qty2, d.bonus, d.sbonus, d.saleprice AS sale_price,
       d.orgsaleprice AS original_sale_price, d.costprice AS line_cost_price,
       d.avgcost AS line_avg_cost, d.sochetprice, d.salepricenon,
       d.discount AS line_discount_raw, d.discountamount AS line_discount_amount,
       d.invdisc AS line_invoice_discount, d.tax AS line_tax_rate,
       d.taxamount AS line_tax_amount, d.total AS line_total, d.totalnon,
       d.inventoryorders AS line_inventory_id, d.purchaseorders AS purchase_ref,
       TO_CHAR(d.expirydate,'YYYY-MM-DD') AS expiry_date
FROM smart.s_invoices h
LEFT JOIN smart.sale d ON d.invoiceorders=h.orders
LEFT JOIN smart.items i ON i.orderno=d.itemorders
ORDER BY h.invoicedate, h.orders, d.orderno, d.orders;
SPOOL OFF
SET MARKUP CSV OFF
SET TERMOUT ON
PROMPT Finished: C:\Export\sales_invoices_regular.csv
EXIT SUCCESS ROLLBACK
