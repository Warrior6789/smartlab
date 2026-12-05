-- A borrow request has one approval step only (the class lecturer), so the decision moves onto borrow_requests,
-- like borrow_return_slips already keeps reviewed_by / reviewed_at / review_comment. Who must decide a Pending
-- request is simply the class lecturer. Run part 1, deploy the code that uses the new columns, then run part 2.

-- Part 1
ALTER TABLE borrow_requests ADD COLUMN IF NOT EXISTS reviewed_by uuid REFERENCES users (user_id);
ALTER TABLE borrow_requests ADD COLUMN IF NOT EXISTS reviewed_at timestamptz;
ALTER TABLE borrow_requests ADD COLUMN IF NOT EXISTS review_comment varchar(255);

UPDATE borrow_requests r
SET reviewed_by = a.approver_id,
    reviewed_at = a.decided_at,
    review_comment = CASE WHEN a.status = 'Approved' THEN a.comment END
FROM borrow_approvals a
WHERE a.borrow_request_id = r.borrow_request_id
  AND a.decided_at IS NOT NULL
  AND r.reviewed_at IS NULL;

-- Part 2
DROP TABLE IF EXISTS borrow_approvals;
