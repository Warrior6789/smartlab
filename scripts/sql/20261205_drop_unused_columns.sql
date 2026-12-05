-- Columns no code reads or writes anymore, and the BORROW_APPROVE permission no endpoint checks since loan extensions were dropped.
-- team_formation_status never drove a rule (always NotStarted) and team_formation_opened_at was never filled.
ALTER TABLE classes DROP CONSTRAINT IF EXISTS ck_classes_team_formation_status;
ALTER TABLE classes DROP COLUMN IF EXISTS team_formation_status;
ALTER TABLE classes DROP COLUMN IF EXISTS team_formation_opened_at;

ALTER TABLE component_images DROP COLUMN IF EXISTS annotation_url;
ALTER TABLE component_specs DROP COLUMN IF EXISTS confidence_score;

DELETE FROM role_permissions
WHERE permission_id IN (SELECT permission_id FROM permissions WHERE permission_code = 'BORROW_APPROVE');
DELETE FROM permissions WHERE permission_code = 'BORROW_APPROVE';
