ALTER TABLE stock_disposals DROP CONSTRAINT IF EXISTS chk_stock_disposals_status;
ALTER TABLE stock_disposals ADD CONSTRAINT chk_stock_disposals_status CHECK (status IN ('Pending', 'Completed', 'Rejected', 'Cancelled'));
