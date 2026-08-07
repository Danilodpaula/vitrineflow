ALTER TABLE website_checks
    ADD COLUMN IF NOT EXISTS quality_status text NOT NULL DEFAULT 'not_checked',
    ADD COLUMN IF NOT EXISTS quality_score integer,
    ADD COLUMN IF NOT EXISTS quality_checks jsonb NOT NULL DEFAULT '[]'::jsonb;

UPDATE website_checks
SET mobile_status = 'not_checked'
WHERE mobile_status IS NULL;

ALTER TABLE website_checks
    ALTER COLUMN mobile_status SET DEFAULT 'not_checked',
    ALTER COLUMN mobile_status SET NOT NULL;

ALTER TABLE website_checks
    DROP CONSTRAINT IF EXISTS website_checks_mobile_status_allowed;

ALTER TABLE website_checks
    ADD CONSTRAINT website_checks_mobile_status_allowed
    CHECK (mobile_status IN ('not_checked', 'ready', 'needs_attention'));

ALTER TABLE website_checks
    DROP CONSTRAINT IF EXISTS website_checks_quality_status_allowed;

ALTER TABLE website_checks
    ADD CONSTRAINT website_checks_quality_status_allowed
    CHECK (quality_status IN ('not_checked', 'good', 'needs_attention', 'critical'));

ALTER TABLE website_checks
    DROP CONSTRAINT IF EXISTS website_checks_quality_score_range;

ALTER TABLE website_checks
    ADD CONSTRAINT website_checks_quality_score_range
    CHECK (quality_score IS NULL OR quality_score BETWEEN 0 AND 100);
