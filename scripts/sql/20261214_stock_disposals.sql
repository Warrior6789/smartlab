CREATE TABLE IF NOT EXISTS stock_disposals (
    disposal_id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    disposal_code varchar(30) NOT NULL UNIQUE,
    room_id uuid NOT NULL REFERENCES lab_rooms(room_id),
    reason text NOT NULL,
    note text NULL,
    status varchar(20) NOT NULL DEFAULT 'Pending',
    created_by uuid NOT NULL REFERENCES users(user_id),
    created_at timestamptz NOT NULL DEFAULT now(),
    reviewed_by uuid NULL REFERENCES users(user_id),
    reviewed_at timestamptz NULL,
    review_note text NULL,
    updated_at timestamptz NULL,
    CONSTRAINT chk_stock_disposals_status CHECK (status IN ('Pending', 'Completed', 'Rejected'))
);

CREATE INDEX IF NOT EXISTS ix_stock_disposals_room_id ON stock_disposals(room_id);
CREATE INDEX IF NOT EXISTS ix_stock_disposals_status ON stock_disposals(status);

CREATE TABLE IF NOT EXISTS stock_disposal_items (
    disposal_item_id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    disposal_id uuid NOT NULL REFERENCES stock_disposals(disposal_id) ON DELETE CASCADE,
    component_id uuid NOT NULL REFERENCES components(component_id),
    cabinet_id uuid NOT NULL REFERENCES storage_cabinets(cabinet_id),
    item_id uuid NULL REFERENCES component_items(item_id),
    quantity integer NOT NULL DEFAULT 1,
    note text NULL,
    CONSTRAINT chk_stock_disposal_items_qty CHECK (quantity > 0)
);

CREATE INDEX IF NOT EXISTS ix_stock_disposal_items_disposal_id ON stock_disposal_items(disposal_id);
