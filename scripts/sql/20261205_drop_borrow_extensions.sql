-- Loan extensions were dropped: a student who needs more time returns the goods with a return slip.
-- The table had no rows and nothing else referenced it.
DROP TABLE IF EXISTS borrow_extensions;

DELETE FROM system_settings
WHERE setting_key IN ('BORROW_EXTENSION_MAX_DAYS', 'BORROW_EXTENSION_MAX_TIMES');
