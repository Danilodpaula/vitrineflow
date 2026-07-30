CREATE TABLE IF NOT EXISTS schema_migrations (
    version text PRIMARY KEY,
    description text NOT NULL,
    applied_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS businesses (
    id uuid PRIMARY KEY,
    display_name text NOT NULL,
    legal_name text,
    segment text NOT NULL,
    city text NOT NULL,
    state text NOT NULL,
    is_fictitious boolean NOT NULL DEFAULT true,
    status text NOT NULL DEFAULT 'test_record',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT businesses_display_name_not_blank CHECK (length(trim(display_name)) > 0),
    CONSTRAINT businesses_segment_not_blank CHECK (length(trim(segment)) > 0),
    CONSTRAINT businesses_city_not_blank CHECK (length(trim(city)) > 0),
    CONSTRAINT businesses_state_not_blank CHECK (length(trim(state)) > 0),
    CONSTRAINT businesses_test_unique UNIQUE (display_name, segment, city, state, is_fictitious)
);

CREATE TABLE IF NOT EXISTS data_sources (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    source_name text NOT NULL,
    source_type text NOT NULL DEFAULT 'manual_test',
    source_url text,
    obtained_at date NOT NULL,
    confidence text NOT NULL DEFAULT 'manual_test',
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT data_sources_source_name_not_blank CHECK (length(trim(source_name)) > 0)
);

CREATE INDEX IF NOT EXISTS idx_data_sources_business_id
    ON data_sources (business_id);

CREATE TABLE IF NOT EXISTS website_checks (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    checked_at timestamptz NOT NULL DEFAULT now(),
    website_url text,
    status text NOT NULL,
    mobile_status text,
    notes text
);

CREATE INDEX IF NOT EXISTS idx_website_checks_business_id
    ON website_checks (business_id);

CREATE TABLE IF NOT EXISTS lead_scores (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    scored_at timestamptz NOT NULL DEFAULT now(),
    investment_capacity_score integer NOT NULL,
    digital_need_score integer NOT NULL,
    sales_ease_score integer NOT NULL,
    final_score integer NOT NULL,
    rule_version text NOT NULL,
    justification jsonb NOT NULL DEFAULT '{}'::jsonb,
    automatic_signals jsonb NOT NULL DEFAULT '[]'::jsonb,
    manual_confirmations jsonb NOT NULL DEFAULT '[]'::jsonb,
    CONSTRAINT lead_scores_investment_range CHECK (investment_capacity_score BETWEEN 0 AND 40),
    CONSTRAINT lead_scores_need_range CHECK (digital_need_score BETWEEN 0 AND 40),
    CONSTRAINT lead_scores_sales_range CHECK (sales_ease_score BETWEEN 0 AND 20),
    CONSTRAINT lead_scores_final_range CHECK (final_score BETWEEN 0 AND 100)
);

CREATE INDEX IF NOT EXISTS idx_lead_scores_business_id
    ON lead_scores (business_id);

CREATE TABLE IF NOT EXISTS contact_history (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    contact_type text NOT NULL,
    channel text NOT NULL,
    status text NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    summary text,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS idx_contact_history_business_id
    ON contact_history (business_id);

CREATE TABLE IF NOT EXISTS blocklist_entries (
    id uuid PRIMARY KEY,
    business_id uuid REFERENCES businesses(id) ON DELETE SET NULL,
    business_identifier text NOT NULL,
    reason text NOT NULL,
    source text NOT NULL,
    blocked_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT blocklist_identifier_not_blank CHECK (length(trim(business_identifier)) > 0)
);

CREATE INDEX IF NOT EXISTS idx_blocklist_entries_business_identifier
    ON blocklist_entries (business_identifier);

CREATE TABLE IF NOT EXISTS audit_logs (
    id uuid PRIMARY KEY,
    entity_type text NOT NULL,
    entity_id uuid,
    action text NOT NULL,
    actor text NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    details jsonb NOT NULL DEFAULT '{}'::jsonb
);

CREATE INDEX IF NOT EXISTS idx_audit_logs_entity
    ON audit_logs (entity_type, entity_id);
