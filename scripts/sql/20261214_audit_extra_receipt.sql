ALTER TABLE inventory_audit_extras
    ADD COLUMN IF NOT EXISTS receipt_id uuid NULL REFERENCES stock_receipts(receipt_id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS ix_inventory_audit_extras_receipt_id
    ON inventory_audit_extras (receipt_id)
    WHERE receipt_id IS NOT NULL;
