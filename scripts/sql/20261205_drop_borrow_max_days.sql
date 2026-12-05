-- BORROW_MAX_DAYS stopped being read when borrowing moved to the class semester; nothing uses it anymore.
DELETE FROM system_settings
WHERE setting_key = 'BORROW_MAX_DAYS';
