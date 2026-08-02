CREATE TABLE IF NOT EXISTS previews (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    lead_score_id uuid NOT NULL REFERENCES lead_scores(id) ON DELETE CASCADE,
    token text NOT NULL UNIQUE,
    template_key text NOT NULL,
    status text NOT NULL DEFAULT 'active',
    content jsonb NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz NOT NULL,
    CONSTRAINT previews_status_allowed CHECK (status IN ('active', 'expired', 'revoked')),
    CONSTRAINT previews_token_not_blank CHECK (length(trim(token)) >= 24),
    CONSTRAINT previews_expiration_after_creation CHECK (expires_at > created_at)
);

CREATE INDEX IF NOT EXISTS idx_previews_business_latest
    ON previews (business_id, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_previews_expiration
    ON previews (expires_at)
    WHERE status = 'active';
