CREATE INDEX IF NOT EXISTS idx_businesses_retention_updated_at
    ON businesses (updated_at);

CREATE INDEX IF NOT EXISTS idx_contact_history_retention
    ON contact_history (business_id, occurred_at DESC, status);

CREATE INDEX IF NOT EXISTS idx_blocklist_entries_retention
    ON blocklist_entries (business_id, blocked_at DESC)
    WHERE business_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_previews_retention_expiration
    ON previews (expires_at, id);
