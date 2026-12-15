ALTER TABLE inventory_audits
    ALTER COLUMN cabinet_id DROP NOT NULL;

ALTER TABLE inventory_audits
    ADD COLUMN IF NOT EXISTS room_id uuid NULL REFERENCES lab_rooms(room_id),
    ADD COLUMN IF NOT EXISTS tracking_type varchar(30) NULL;

UPDATE inventory_audits a
SET room_id = c.room_id
FROM storage_cabinets c
WHERE a.cabinet_id = c.cabinet_id AND a.room_id IS NULL;

CREATE INDEX IF NOT EXISTS ix_inventory_audits_room_id ON inventory_audits(room_id);
