ALTER TABLE contact_history
    ADD COLUMN IF NOT EXISTS actor text NOT NULL DEFAULT 'local-api',
    ADD COLUMN IF NOT EXISTS metadata jsonb NOT NULL DEFAULT '{}'::jsonb;

DELETE FROM blocklist_entries older
USING blocklist_entries newer
WHERE older.business_id IS NOT NULL
  AND older.business_id = newer.business_id
  AND (
    older.blocked_at < newer.blocked_at
    OR (older.blocked_at = newer.blocked_at AND older.id::text < newer.id::text)
  );

CREATE UNIQUE INDEX IF NOT EXISTS idx_blocklist_entries_business_unique
    ON blocklist_entries (business_id)
    WHERE business_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_contact_history_recent
    ON contact_history (occurred_at DESC, id DESC);
