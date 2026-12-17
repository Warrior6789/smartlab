-- Allow 'Damaged' status on component_items so damaged/burnt items are held out of borrowable stock
-- while remaining in total stock until formally disposed via StockDisposals (-> 'Retired').

ALTER TABLE component_items DROP CONSTRAINT IF EXISTS component_items_status_check;

ALTER TABLE component_items
    ADD CONSTRAINT component_items_status_check
    CHECK (status::text = ANY (ARRAY['Available'::character varying, 'Borrowed'::character varying, 'Damaged'::character varying, 'Lost'::character varying, 'Retired'::character varying]::text[]));
