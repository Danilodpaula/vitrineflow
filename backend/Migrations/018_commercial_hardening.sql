DROP TRIGGER IF EXISTS commercial_pipeline_events_append_only ON commercial_pipeline_events;
DROP TRIGGER IF EXISTS communication_consent_events_append_only ON communication_consent_events;

CREATE SEQUENCE IF NOT EXISTS commercial_pipeline_events_sequence_number_seq;

ALTER TABLE commercial_pipeline_events
    ADD COLUMN IF NOT EXISTS sequence_number bigint;

WITH ordered AS (
    SELECT
        id,
        row_number() OVER (ORDER BY occurred_at, created_at, id) AS sequence_number
    FROM commercial_pipeline_events
)
UPDATE commercial_pipeline_events event
SET sequence_number = ordered.sequence_number
FROM ordered
WHERE event.id = ordered.id
  AND event.sequence_number IS NULL;

SELECT setval(
    'commercial_pipeline_events_sequence_number_seq',
    COALESCE((SELECT max(sequence_number) FROM commercial_pipeline_events), 0) + 1,
    false
);

ALTER SEQUENCE commercial_pipeline_events_sequence_number_seq
    OWNED BY commercial_pipeline_events.sequence_number;

ALTER TABLE commercial_pipeline_events
    ALTER COLUMN sequence_number
        SET DEFAULT nextval('commercial_pipeline_events_sequence_number_seq'),
    ALTER COLUMN sequence_number SET NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS uq_commercial_pipeline_events_sequence_number
    ON commercial_pipeline_events (sequence_number);

DROP INDEX IF EXISTS idx_commercial_pipeline_latest;
CREATE INDEX idx_commercial_pipeline_latest
    ON commercial_pipeline_events (business_id, occurred_at DESC, sequence_number DESC);

CREATE SEQUENCE IF NOT EXISTS communication_consent_events_sequence_number_seq;

ALTER TABLE communication_consent_events
    ADD COLUMN IF NOT EXISTS sequence_number bigint;

WITH ordered AS (
    SELECT
        id,
        row_number() OVER (ORDER BY occurred_at, created_at, id) AS sequence_number
    FROM communication_consent_events
)
UPDATE communication_consent_events event
SET sequence_number = ordered.sequence_number
FROM ordered
WHERE event.id = ordered.id
  AND event.sequence_number IS NULL;

SELECT setval(
    'communication_consent_events_sequence_number_seq',
    COALESCE((SELECT max(sequence_number) FROM communication_consent_events), 0) + 1,
    false
);

ALTER SEQUENCE communication_consent_events_sequence_number_seq
    OWNED BY communication_consent_events.sequence_number;

ALTER TABLE communication_consent_events
    ALTER COLUMN sequence_number
        SET DEFAULT nextval('communication_consent_events_sequence_number_seq'),
    ALTER COLUMN sequence_number SET NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS uq_communication_consent_events_sequence_number
    ON communication_consent_events (sequence_number);

DROP INDEX IF EXISTS idx_communication_consent_latest;
CREATE INDEX idx_communication_consent_latest
    ON communication_consent_events (
        business_id,
        channel,
        occurred_at DESC,
        sequence_number DESC
    );

CREATE TRIGGER commercial_pipeline_events_append_only
    BEFORE UPDATE OR DELETE ON commercial_pipeline_events
    FOR EACH ROW EXECUTE FUNCTION prevent_commercial_event_mutation();

CREATE TRIGGER communication_consent_events_append_only
    BEFORE UPDATE OR DELETE ON communication_consent_events
    FOR EACH ROW EXECUTE FUNCTION prevent_commercial_event_mutation();

INSERT INTO commercial_message_templates (
    id,
    template_type,
    version,
    subject_template,
    body_template,
    actor
)
SELECT
    '10000000-0000-0000-0000-000000000011',
    'initial_email',
    COALESCE(max(version), 0) + 1,
    'Uma prévia privada para {{business_name}}',
    E'Olá, {{business_name}}.\n\nMeu nome é {{sender_name}} e falo pela {{sender_company}}. Entro em contato porque {{contact_reason}}.\n\nPreparei uma prévia privada, disponível somente neste link revisado: {{preview_url}}\n\n{{whatsapp_invitation}}\n\nSe não quiser receber novas mensagens, {{opt_out_instructions}}',
    'system_seed'
FROM commercial_message_templates
WHERE template_type = 'initial_email'
ON CONFLICT DO NOTHING;

INSERT INTO commercial_message_templates (
    id,
    template_type,
    version,
    subject_template,
    body_template,
    actor
)
SELECT
    '10000000-0000-0000-0000-000000000012',
    'proposal',
    COALESCE(max(version), 0) + 1,
    'Proposta e prévia privada para {{business_name}}',
    E'Olá, {{business_name}}.\n\nSou {{sender_name}}, da {{sender_company}}. Esta proposta foi preparada porque {{contact_reason}}.\n\n{{proposal_summary}}\n\nA prévia privada revisada está disponível somente neste link: {{preview_url}}\n\n{{whatsapp_invitation}}\n\nSe não quiser receber novos contatos sobre esta proposta, {{opt_out_instructions}}',
    'system_seed'
FROM commercial_message_templates
WHERE template_type = 'proposal'
ON CONFLICT DO NOTHING;
