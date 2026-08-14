DROP INDEX IF EXISTS idx_previews_expiration;

ALTER TABLE previews
    ADD COLUMN IF NOT EXISTS version integer,
    ADD COLUMN IF NOT EXISTS supersedes_preview_id uuid REFERENCES previews(id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS updated_at timestamptz NOT NULL DEFAULT now();

WITH ordered_versions AS (
    SELECT
        id,
        row_number() OVER (PARTITION BY business_id ORDER BY created_at, id)::integer AS version
    FROM previews
)
UPDATE previews preview
SET version = ordered.version
FROM ordered_versions ordered
WHERE preview.id = ordered.id
  AND preview.version IS NULL;

ALTER TABLE previews
    ALTER COLUMN version SET DEFAULT 1,
    ALTER COLUMN version SET NOT NULL;

UPDATE previews current_preview
SET supersedes_preview_id = previous_preview.id
FROM previews previous_preview
WHERE current_preview.business_id = previous_preview.business_id
  AND current_preview.version = previous_preview.version + 1
  AND current_preview.supersedes_preview_id IS NULL;

CREATE UNIQUE INDEX IF NOT EXISTS idx_previews_business_version
    ON previews (business_id, version);

ALTER TABLE previews
    DROP CONSTRAINT IF EXISTS previews_status_allowed;

UPDATE previews
SET status = CASE status
    WHEN 'active' THEN 'ready'
    WHEN 'revoked' THEN 'rejected'
    WHEN 'expired' THEN 'rejected'
    ELSE status
END;

WITH latest_scores AS (
    SELECT DISTINCT ON (business_id) business_id, id
    FROM lead_scores
    WHERE result IS NOT NULL
    ORDER BY business_id, scored_at DESC, id DESC
)
UPDATE previews preview
SET status = 'superseded', updated_at = now()
FROM latest_scores latest
WHERE preview.business_id = latest.business_id
  AND preview.lead_score_id <> latest.id
  AND preview.status IN ('ready', 'approved');

WITH latest_versions AS (
    SELECT business_id, max(version) AS version
    FROM previews
    GROUP BY business_id
)
UPDATE previews preview
SET status = 'superseded', updated_at = now()
FROM latest_versions latest
WHERE preview.business_id = latest.business_id
  AND preview.version < latest.version
  AND preview.status IN ('ready', 'approved');

ALTER TABLE previews
    ALTER COLUMN status SET DEFAULT 'draft',
    ADD CONSTRAINT previews_status_allowed
        CHECK (status IN ('draft', 'ready', 'approved', 'rejected', 'superseded'));

CREATE INDEX idx_previews_expiration
    ON previews (expires_at)
    WHERE status IN ('ready', 'approved');

CREATE UNIQUE INDEX idx_previews_one_accessible_status_per_business
    ON previews (business_id)
    WHERE status IN ('ready', 'approved');
