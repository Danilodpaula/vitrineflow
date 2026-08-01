ALTER TABLE lead_scores
    ADD COLUMN IF NOT EXISTS result jsonb;

CREATE INDEX IF NOT EXISTS idx_lead_scores_latest
    ON lead_scores (business_id, scored_at DESC);

