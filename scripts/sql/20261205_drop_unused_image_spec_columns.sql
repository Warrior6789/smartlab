-- component_specs.is_ai_extracted was always false and never read; component_images.uploaded_by was written but never
-- shown (audit_logs already records who uploads). Run part 1, deploy the code that ignores both columns, then run part 2.

-- Part 1
ALTER TABLE component_images ALTER COLUMN uploaded_by DROP NOT NULL;

-- Part 2
ALTER TABLE component_specs DROP COLUMN IF EXISTS is_ai_extracted;
ALTER TABLE component_images DROP COLUMN IF EXISTS uploaded_by;
