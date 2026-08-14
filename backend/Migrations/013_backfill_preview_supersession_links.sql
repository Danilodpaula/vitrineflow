UPDATE previews current_preview
SET supersedes_preview_id = previous_preview.id
FROM previews previous_preview
WHERE current_preview.business_id = previous_preview.business_id
  AND current_preview.version = previous_preview.version + 1
  AND current_preview.supersedes_preview_id IS NULL;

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

CREATE UNIQUE INDEX IF NOT EXISTS idx_previews_one_accessible_status_per_business
    ON previews (business_id)
    WHERE status IN ('ready', 'approved');
