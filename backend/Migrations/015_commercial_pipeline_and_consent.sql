CREATE TABLE IF NOT EXISTS commercial_pipeline_events (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    status text NOT NULL,
    reason text NOT NULL,
    source text NOT NULL DEFAULT 'manual_admin',
    actor text NOT NULL,
    human_decision_id uuid REFERENCES human_decisions(id) ON DELETE SET NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT commercial_pipeline_status_allowed
        CHECK (status IN (
            'approved',
            'contacted',
            'interested',
            'refused',
            'no_response',
            'removed',
            'converted'
        )),
    CONSTRAINT commercial_pipeline_reason_not_blank
        CHECK (length(trim(reason)) BETWEEN 3 AND 500),
    CONSTRAINT commercial_pipeline_source_not_blank
        CHECK (length(trim(source)) > 0)
);

CREATE INDEX IF NOT EXISTS idx_commercial_pipeline_latest
    ON commercial_pipeline_events (business_id, occurred_at DESC, id DESC);

CREATE TABLE IF NOT EXISTS communication_consent_events (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    channel text NOT NULL,
    event_type text NOT NULL,
    origin text NOT NULL,
    categories text[] NOT NULL,
    evidence text,
    actor text NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT communication_consent_channel_allowed
        CHECK (channel IN ('email', 'phone', 'whatsapp', 'in_person', 'other')),
    CONSTRAINT communication_consent_event_allowed
        CHECK (event_type IN ('granted', 'revoked', 'inbound_initiated')),
    CONSTRAINT communication_consent_origin_not_blank
        CHECK (length(trim(origin)) BETWEEN 3 AND 120),
    CONSTRAINT communication_consent_categories_present
        CHECK (cardinality(categories) BETWEEN 1 AND 12),
    CONSTRAINT communication_consent_expiration_valid
        CHECK (expires_at IS NULL OR expires_at > occurred_at)
);

CREATE INDEX IF NOT EXISTS idx_communication_consent_latest
    ON communication_consent_events (business_id, channel, occurred_at DESC, id DESC);

CREATE INDEX IF NOT EXISTS idx_communication_consent_categories
    ON communication_consent_events USING gin (categories);

CREATE TABLE IF NOT EXISTS commercial_responses (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    response_type text NOT NULL,
    channel text NOT NULL,
    summary text NOT NULL,
    actor text NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT commercial_response_type_allowed
        CHECK (response_type IN ('positive', 'negative', 'no_response', 'opt_out')),
    CONSTRAINT commercial_response_channel_allowed
        CHECK (channel IN ('email', 'phone', 'whatsapp', 'in_person', 'other')),
    CONSTRAINT commercial_response_summary_not_blank
        CHECK (length(trim(summary)) BETWEEN 3 AND 500)
);

CREATE INDEX IF NOT EXISTS idx_commercial_responses_latest
    ON commercial_responses (business_id, occurred_at DESC, id DESC);

CREATE TABLE IF NOT EXISTS commercial_message_templates (
    id uuid PRIMARY KEY,
    template_type text NOT NULL,
    version integer NOT NULL,
    subject_template text NOT NULL,
    body_template text NOT NULL,
    actor text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT commercial_template_type_allowed
        CHECK (template_type IN ('initial_email', 'follow_up', 'proposal')),
    CONSTRAINT commercial_template_version_positive
        CHECK (version > 0),
    CONSTRAINT commercial_template_subject_not_blank
        CHECK (length(trim(subject_template)) BETWEEN 3 AND 200),
    CONSTRAINT commercial_template_body_not_blank
        CHECK (length(trim(body_template)) BETWEEN 20 AND 5000),
    CONSTRAINT commercial_template_type_version_unique
        UNIQUE (template_type, version)
);

CREATE TABLE IF NOT EXISTS commercial_template_reviews (
    id uuid PRIMARY KEY,
    template_id uuid NOT NULL REFERENCES commercial_message_templates(id) ON DELETE CASCADE,
    decision text NOT NULL,
    reason text NOT NULL,
    actor text NOT NULL,
    reviewed_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT commercial_template_review_decision_allowed
        CHECK (decision IN ('approved', 'rejected')),
    CONSTRAINT commercial_template_review_reason_not_blank
        CHECK (length(trim(reason)) BETWEEN 5 AND 500)
);

CREATE INDEX IF NOT EXISTS idx_commercial_template_reviews_latest
    ON commercial_template_reviews (template_id, reviewed_at DESC, id DESC);

CREATE OR REPLACE FUNCTION prevent_commercial_event_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_OP = 'UPDATE' THEN
        RAISE EXCEPTION '% is append-only and cannot be updated', TG_TABLE_NAME;
    END IF;

    IF TG_OP = 'DELETE'
       AND EXISTS (SELECT 1 FROM businesses WHERE id = OLD.business_id) THEN
        RAISE EXCEPTION '% is append-only and cannot be deleted directly', TG_TABLE_NAME;
    END IF;

    RETURN OLD;
END;
$$;

DROP TRIGGER IF EXISTS commercial_pipeline_events_append_only ON commercial_pipeline_events;
CREATE TRIGGER commercial_pipeline_events_append_only
    BEFORE UPDATE OR DELETE ON commercial_pipeline_events
    FOR EACH ROW EXECUTE FUNCTION prevent_commercial_event_mutation();

DROP TRIGGER IF EXISTS communication_consent_events_append_only ON communication_consent_events;
CREATE TRIGGER communication_consent_events_append_only
    BEFORE UPDATE OR DELETE ON communication_consent_events
    FOR EACH ROW EXECUTE FUNCTION prevent_commercial_event_mutation();

DROP TRIGGER IF EXISTS commercial_responses_append_only ON commercial_responses;
CREATE TRIGGER commercial_responses_append_only
    BEFORE UPDATE OR DELETE ON commercial_responses
    FOR EACH ROW EXECUTE FUNCTION prevent_commercial_event_mutation();

CREATE OR REPLACE FUNCTION prevent_commercial_template_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION '% is append-only and cannot be changed', TG_TABLE_NAME;
END;
$$;

DROP TRIGGER IF EXISTS commercial_message_templates_append_only ON commercial_message_templates;
CREATE TRIGGER commercial_message_templates_append_only
    BEFORE UPDATE OR DELETE ON commercial_message_templates
    FOR EACH ROW EXECUTE FUNCTION prevent_commercial_template_mutation();

DROP TRIGGER IF EXISTS commercial_template_reviews_append_only ON commercial_template_reviews;
CREATE TRIGGER commercial_template_reviews_append_only
    BEFORE UPDATE OR DELETE ON commercial_template_reviews
    FOR EACH ROW EXECUTE FUNCTION prevent_commercial_template_mutation();

INSERT INTO commercial_message_templates (
    id,
    template_type,
    version,
    subject_template,
    body_template,
    actor
)
VALUES
    (
        '10000000-0000-0000-0000-000000000001',
        'initial_email',
        1,
        'Uma ideia para {{business_name}}',
        E'Olá, {{business_name}}.\n\nMeu nome é {{sender_name}} e falo pela {{sender_company}}. Entro em contato porque {{contact_reason}}.\n\nSe não quiser receber novas mensagens, {{opt_out_instructions}}',
        'system_seed'
    ),
    (
        '10000000-0000-0000-0000-000000000002',
        'follow_up',
        1,
        'Retomando o contato sobre {{business_name}}',
        E'Olá, {{business_name}}.\n\nSou {{sender_name}}, da {{sender_company}}. Retomo nossa conversa porque {{contact_reason}}.\n\nSe preferir encerrar o contato, {{opt_out_instructions}}',
        'system_seed'
    ),
    (
        '10000000-0000-0000-0000-000000000003',
        'proposal',
        1,
        'Proposta para {{business_name}}',
        E'Olá, {{business_name}}.\n\nSou {{sender_name}}, da {{sender_company}}. Esta proposta foi preparada porque {{contact_reason}}.\n\n{{proposal_summary}}\n\nSe não quiser receber novos contatos sobre esta proposta, {{opt_out_instructions}}',
        'system_seed'
    )
ON CONFLICT (id) DO NOTHING;
