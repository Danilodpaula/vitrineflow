CREATE TABLE IF NOT EXISTS enrichment_runs (
    id uuid PRIMARY KEY,
    business_id uuid NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    idempotency_key text NOT NULL,
    input_fingerprint text NOT NULL,
    content_fingerprint text NOT NULL,
    policy_version text NOT NULL,
    composer_version text NOT NULL,
    status text NOT NULL,
    actor text NOT NULL,
    draft jsonb NOT NULL,
    conflicts jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    completed_at timestamptz NOT NULL,
    CONSTRAINT enrichment_runs_idempotency_key_not_blank
        CHECK (length(trim(idempotency_key)) BETWEEN 1 AND 200),
    CONSTRAINT enrichment_runs_input_fingerprint_sha256
        CHECK (input_fingerprint ~ '^[0-9a-f]{64}$'),
    CONSTRAINT enrichment_runs_content_fingerprint_sha256
        CHECK (content_fingerprint ~ '^[0-9a-f]{64}$'),
    CONSTRAINT enrichment_runs_policy_version_not_blank
        CHECK (length(trim(policy_version)) > 0),
    CONSTRAINT enrichment_runs_composer_version_not_blank
        CHECK (length(trim(composer_version)) > 0),
    CONSTRAINT enrichment_runs_status_allowed
        CHECK (status IN ('complete')),
    CONSTRAINT enrichment_runs_actor_not_blank
        CHECK (length(trim(actor)) BETWEEN 1 AND 120),
    CONSTRAINT enrichment_runs_draft_object
        CHECK (jsonb_typeof(draft) = 'object'),
    CONSTRAINT enrichment_runs_conflicts_array
        CHECK (jsonb_typeof(conflicts) = 'array'),
    CONSTRAINT enrichment_runs_completion_valid
        CHECK (completed_at >= created_at - interval '10 minutes'),
    CONSTRAINT enrichment_runs_business_idempotency_unique
        UNIQUE (business_id, idempotency_key),
    CONSTRAINT enrichment_runs_business_input_fingerprint_unique
        UNIQUE (business_id, input_fingerprint),
    CONSTRAINT enrichment_runs_business_content_fingerprint_unique
        UNIQUE (business_id, content_fingerprint)
);

CREATE INDEX IF NOT EXISTS idx_enrichment_runs_latest_complete
    ON enrichment_runs (business_id, completed_at DESC, id DESC)
    WHERE status = 'complete';

CREATE TABLE IF NOT EXISTS enrichment_evidence (
    id uuid PRIMARY KEY,
    run_id uuid NOT NULL REFERENCES enrichment_runs(id) ON DELETE CASCADE,
    field_key text NOT NULL,
    value jsonb NOT NULL,
    source_type text NOT NULL,
    source_reference text NOT NULL,
    observed_at timestamptz NOT NULL,
    extractor_version text NOT NULL,
    confidence text NOT NULL,
    attribution text,
    license_reference text,
    authorization_reference text,
    authorized_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT enrichment_evidence_field_key_format
        CHECK (field_key ~ '^[a-z][a-z0-9_]{0,79}$'),
    CONSTRAINT enrichment_evidence_forbidden_fields
        CHECK (field_key !~ '(^|_)(cpf|socio|socios|partner|partners|shareholder|shareholders|qsa|credential|credentials|password|senha|secret|secrets|email|phone|telefone|celular|whatsapp|contact|contato)(_|$)'),
    CONSTRAINT enrichment_evidence_value_not_null
        CHECK (value <> 'null'::jsonb),
    CONSTRAINT enrichment_evidence_source_allowed
        CHECK (source_type IN (
            'cnpj_open_data',
            'official_website',
            'openstreetmap',
            'client_authorized',
            'google_places'
        )),
    CONSTRAINT enrichment_evidence_source_field_allowed
        CHECK (
            (source_type = 'cnpj_open_data' AND field_key IN (
                'business_name', 'legal_name', 'segment', 'location', 'city',
                'state', 'registration_status'
            ))
            OR (source_type = 'official_website' AND field_key IN (
                'business_name', 'segment', 'location', 'city', 'state',
                'website', 'description', 'services', 'opening_hours', 'tagline'
            ))
            OR (source_type = 'openstreetmap' AND field_key IN (
                'business_name', 'location', 'city', 'state', 'latitude',
                'longitude', 'category'
            ))
            OR (source_type = 'client_authorized' AND field_key IN (
                'business_name', 'legal_name', 'segment', 'location', 'city',
                'state', 'website', 'description', 'services', 'opening_hours',
                'tagline', 'assets', 'photos', 'images', 'logo', 'reviews',
                'testimonials'
            ))
            OR (source_type = 'google_places' AND field_key = 'google_place_match')
        ),
    CONSTRAINT enrichment_evidence_source_reference_not_blank
        CHECK (length(trim(source_reference)) BETWEEN 1 AND 2000),
    CONSTRAINT enrichment_evidence_extractor_version_not_blank
        CHECK (length(trim(extractor_version)) BETWEEN 1 AND 120),
    CONSTRAINT enrichment_evidence_confidence_allowed
        CHECK (confidence IN ('high', 'medium', 'low', 'blocked')),
    CONSTRAINT enrichment_evidence_client_authorization_required
        CHECK (
            source_type <> 'client_authorized'
            OR (
                authorization_reference IS NOT NULL
                AND length(trim(authorization_reference)) BETWEEN 1 AND 500
                AND authorized_at IS NOT NULL
            )
        ),
    CONSTRAINT enrichment_evidence_osm_attribution_required
        CHECK (
            source_type <> 'openstreetmap'
            OR (
                attribution = '© OpenStreetMap contributors'
                AND trim(license_reference) IN (
                    'https://www.openstreetmap.org/copyright',
                    'https://www.openstreetmap.org/copyright/'
                )
                AND source_reference ~ '^https://www\.openstreetmap\.org/(node|way|relation)/[1-9][0-9]*$'
            )
        ),
    CONSTRAINT enrichment_evidence_licensed_content_authorized
        CHECK (
            field_key NOT IN ('assets', 'photos', 'images', 'logo', 'reviews', 'testimonials')
            OR (
                source_type = 'client_authorized'
                AND license_reference IS NOT NULL
                AND length(trim(license_reference)) BETWEEN 1 AND 500
            )
        ),
    CONSTRAINT enrichment_evidence_google_metadata_only
        CHECK (
            source_type <> 'google_places'
            OR (
                field_key = 'google_place_match'
                AND jsonb_typeof(value) = 'object'
                AND (value ? 'place_id' OR value ? 'placeId')
                AND (
                    value - ARRAY[
                        'place_id', 'placeId', 'matched', 'match_status', 'matchStatus',
                        'match_score', 'matchScore', 'match_confidence', 'matchConfidence',
                        'match_method', 'matchMethod', 'match_version', 'matchVersion',
                        'identity_confidence', 'identityConfidence', 'name_similarity',
                        'nameSimilarity', 'observed_at', 'observedAt', 'candidate_count',
                        'candidateCount'
                    ]::text[]
                ) = '{}'::jsonb
            )
        )
);

CREATE INDEX IF NOT EXISTS idx_enrichment_evidence_run_field
    ON enrichment_evidence (run_id, field_key, observed_at, id);

CREATE TABLE IF NOT EXISTS enrichment_resolved_fields (
    id uuid PRIMARY KEY,
    run_id uuid NOT NULL REFERENCES enrichment_runs(id) ON DELETE CASCADE,
    field_key text NOT NULL,
    value jsonb,
    confidence text NOT NULL,
    is_assertion boolean NOT NULL,
    has_conflict boolean NOT NULL DEFAULT false,
    decision text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT enrichment_resolved_fields_run_field_unique
        UNIQUE (run_id, field_key),
    CONSTRAINT enrichment_resolved_fields_field_key_format
        CHECK (field_key ~ '^[a-z][a-z0-9_]{0,79}$'),
    CONSTRAINT enrichment_resolved_fields_confidence_allowed
        CHECK (confidence IN ('high', 'medium', 'low', 'blocked')),
    CONSTRAINT enrichment_resolved_fields_decision_not_blank
        CHECK (length(trim(decision)) > 0),
    CONSTRAINT enrichment_resolved_fields_assertion_safe
        CHECK (
            (
                is_assertion
                AND value IS NOT NULL
                AND confidence IN ('high', 'medium')
                AND NOT has_conflict
            )
            OR (
                NOT is_assertion
                AND value IS NULL
            )
        ),
    CONSTRAINT enrichment_resolved_fields_conflict_blocked
        CHECK (NOT has_conflict OR (confidence = 'blocked' AND NOT is_assertion))
);

CREATE INDEX IF NOT EXISTS idx_enrichment_resolved_fields_run
    ON enrichment_resolved_fields (run_id, field_key);

CREATE TABLE IF NOT EXISTS enrichment_field_provenance (
    resolved_field_id uuid NOT NULL REFERENCES enrichment_resolved_fields(id) ON DELETE CASCADE,
    evidence_id uuid NOT NULL REFERENCES enrichment_evidence(id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (resolved_field_id, evidence_id)
);

CREATE INDEX IF NOT EXISTS idx_enrichment_field_provenance_evidence
    ON enrichment_field_provenance (evidence_id, resolved_field_id);
