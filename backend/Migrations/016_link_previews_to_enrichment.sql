ALTER TABLE previews
    ADD COLUMN IF NOT EXISTS enrichment_run_id uuid
        REFERENCES enrichment_runs(id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS idx_previews_enrichment_run
    ON previews (enrichment_run_id)
    WHERE enrichment_run_id IS NOT NULL;
