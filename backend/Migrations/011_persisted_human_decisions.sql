CREATE TABLE IF NOT EXISTS human_decisions (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    action_type text NOT NULL,
    decision text NOT NULL,
    reason text NOT NULL,
    actor text NOT NULL,
    decided_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT human_decisions_action_allowed
        CHECK (action_type IN ('contact', 'proposal', 'publication', 'billing')),
    CONSTRAINT human_decisions_decision_allowed
        CHECK (decision IN ('approved', 'rejected', 'deferred')),
    CONSTRAINT human_decisions_reason_not_blank
        CHECK (length(trim(reason)) >= 5)
);

CREATE INDEX IF NOT EXISTS idx_human_decisions_latest
    ON human_decisions (business_id, action_type, decided_at DESC, id DESC);
