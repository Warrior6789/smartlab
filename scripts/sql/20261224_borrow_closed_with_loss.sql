-- Add ClosedWithLoss terminal status for borrow_requests that closed with one or more Lost items,
-- so lost/disposed borrow orders are clearly separated from Returned orders.

ALTER TABLE borrow_requests DROP CONSTRAINT IF EXISTS borrow_requests_status_check;

ALTER TABLE borrow_requests ADD CONSTRAINT borrow_requests_status_check CHECK (
    (status)::text = ANY ((ARRAY[
        'Pending'::character varying,
        'Approved'::character varying,
        'Ready'::character varying,
        'Borrowing'::character varying,
        'Returned'::character varying,
        'ClosedWithLoss'::character varying,
        'Overdue'::character varying,
        'Rejected'::character varying,
        'Cancelled'::character varying
    ])::text[])
);

-- Migrate existing closed borrow requests that have at least one Lost item from Returned -> ClosedWithLoss.
UPDATE borrow_requests br
SET status = 'ClosedWithLoss'
WHERE br.status = 'Returned'
  AND EXISTS (
      SELECT 1
      FROM borrow_items bi
      WHERE bi.borrow_request_id = br.borrow_request_id
        AND bi.status = 'Lost'
  );
