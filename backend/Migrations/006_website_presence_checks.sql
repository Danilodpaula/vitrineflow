ALTER TABLE website_checks
    ADD COLUMN IF NOT EXISTS source text NOT NULL DEFAULT 'imported',
    ADD COLUMN IF NOT EXISTS final_url text,
    ADD COLUMN IF NOT EXISTS http_status_code integer,
    ADD COLUMN IF NOT EXISTS error_code text,
    ADD COLUMN IF NOT EXISTS error_message text,
    ADD COLUMN IF NOT EXISTS evidence jsonb NOT NULL DEFAULT '{}'::jsonb,
    ADD COLUMN IF NOT EXISTS duration_ms integer;

UPDATE website_checks
SET status = 'pending'
WHERE status = 'pending_test_check';

ALTER TABLE website_checks
    DROP CONSTRAINT IF EXISTS website_checks_status_allowed;

ALTER TABLE website_checks
    ADD CONSTRAINT website_checks_status_allowed
    CHECK (status IN ('pending', 'verified', 'failed', 'unavailable'));

ALTER TABLE website_checks
    DROP CONSTRAINT IF EXISTS website_checks_source_allowed;

ALTER TABLE website_checks
    ADD CONSTRAINT website_checks_source_allowed
    CHECK (source IN ('provided', 'imported', 'not_available'));

CREATE INDEX IF NOT EXISTS idx_website_checks_latest
    ON website_checks (business_id, checked_at DESC);
