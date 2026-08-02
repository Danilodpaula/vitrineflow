CREATE TABLE IF NOT EXISTS qualification_reviews (
    id uuid PRIMARY KEY,
    lead_score_id uuid NOT NULL REFERENCES lead_scores(id) ON DELETE CASCADE,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    decision text NOT NULL,
    reason text NOT NULL,
    actor text NOT NULL,
    reviewed_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT qualification_reviews_decision_allowed
        CHECK (decision IN ('approved', 'rejected', 'deferred')),
    CONSTRAINT qualification_reviews_reason_not_blank
        CHECK (length(trim(reason)) > 0)
);

CREATE INDEX IF NOT EXISTS idx_qualification_reviews_latest
    ON qualification_reviews (lead_score_id, reviewed_at DESC);

CREATE INDEX IF NOT EXISTS idx_qualification_reviews_business
    ON qualification_reviews (business_id, reviewed_at DESC);
