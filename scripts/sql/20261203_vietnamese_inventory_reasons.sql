-- Ledger reasons written before 2026-12-03 started with the English status ("Lost: ...", "Retired: ...").
-- New rows use "Thất lạc: ..." and "Thanh lý: ...". "Lost -> ..." (found again) is read by the reports and stays.
UPDATE inventory_transactions
SET reason = 'Thất lạc: ' || substring(reason FROM 7)
WHERE reason LIKE 'Lost: %';

UPDATE inventory_transactions
SET reason = 'Thanh lý: ' || substring(reason FROM 10)
WHERE reason LIKE 'Retired: %';
