-- Thêm phạm vi kiểm kê theo danh mục linh kiện (tùy chọn)
ALTER TABLE inventory_audits
    ADD COLUMN IF NOT EXISTS category_id uuid;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'inventory_audits_category_id_fkey'
    ) THEN
        ALTER TABLE inventory_audits
            ADD CONSTRAINT inventory_audits_category_id_fkey
            FOREIGN KEY (category_id) REFERENCES component_categories (category_id)
            ON DELETE SET NULL;
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_inventory_audits_category_id
    ON inventory_audits (category_id);
