-- Hardens enrichment provenance, provider metadata, PII exclusion, and
-- preview-to-run ownership. Existing cross-scope rows intentionally make the
-- migration fail instead of being silently rewritten or discarded.

CREATE OR REPLACE FUNCTION vitrineflow_contains_restricted_personal_data(value text)
RETURNS boolean
LANGUAGE sql
IMMUTABLE
PARALLEL SAFE
AS $$
    SELECT COALESCE(value, '') ~* (
        '[[:alnum:]._%+-]+@[[:alnum:].-]+[.][[:alpha:]]{2,}'
        || '|(^|[^0-9])[0-9]{3}[.]?[[:space:]]*[0-9]{3}[.]?[[:space:]]*[0-9]{3}-?[[:space:]]*[0-9]{2}([^0-9]|$)'
        || '|(^|[^0-9])(\+?[[:space:]]*55[[:space:].-]*)?(\(?[1-9][0-9]\)?[[:space:].-]*)?(9[0-9]{4}|[2-9][0-9]{3})[[:space:].-]?[0-9]{4}([^0-9]|$)'
        || '|(^|[^[:alnum:]_])(cpf|whats(app)?|telefone|celular|phone|socio|sócio|socios|sócios|qsa|shareholder|shareholders)([^[:alnum:]_]|$)'
        || '|(password|passwd|senha|api[_-]?key|client[_-]?secret|access[_-]?token|auth[_-]?token|bearer)[[:space:]]*[:=]'
    );
$$;

ALTER TABLE enrichment_runs
    DROP CONSTRAINT IF EXISTS enrichment_runs_id_business_unique;

ALTER TABLE enrichment_runs
    ADD CONSTRAINT enrichment_runs_id_business_unique
        UNIQUE (id, business_id);

ALTER TABLE enrichment_evidence
    ADD COLUMN IF NOT EXISTS business_id uuid;

UPDATE enrichment_evidence evidence
SET business_id = run.business_id
FROM enrichment_runs run
WHERE evidence.run_id = run.id
  AND evidence.business_id IS NULL;

ALTER TABLE enrichment_evidence
    ALTER COLUMN business_id SET NOT NULL,
    DROP CONSTRAINT IF EXISTS enrichment_evidence_id_run_business_field_unique;

-- Quarantine evidence emitted by the pre-hardening automatic orchestrator.
-- Explicitly manual_validated fixtures retain their identity semantics; other
-- generated fixture assertions become non-assertable legacy evidence. A mere
-- successful HTTP check becomes observed_website with low confidence.
ALTER TABLE enrichment_evidence
    DROP CONSTRAINT IF EXISTS enrichment_evidence_source_allowed,
    DROP CONSTRAINT IF EXISTS enrichment_evidence_source_field_allowed;

UPDATE enrichment_resolved_fields field
SET value = NULL,
    confidence = 'blocked',
    is_assertion = false,
    has_conflict = false,
    decision = 'legacy_automatic_evidence_quarantined'
WHERE EXISTS (
    SELECT 1
    FROM enrichment_field_provenance provenance
    INNER JOIN enrichment_evidence evidence ON evidence.id = provenance.evidence_id
    WHERE provenance.resolved_field_id = field.id
      AND (
          (
              evidence.source_type = 'client_authorized'
              AND evidence.source_reference LIKE 'local-fixture:%'
              AND evidence.authorization_reference LIKE 'validated-local-source:%'
          )
          OR (
              evidence.source_type = 'official_website'
              AND evidence.extractor_version = 'website-presence/1.0'
          )
      )
);

UPDATE enrichment_runs run
SET draft = run.draft || jsonb_build_object(
        'businessName', NULL,
        'segment', NULL,
        'location', NULL,
        'website', NULL,
        'heroTitle', 'Uma presença digital mais clara',
        'services', '[]'::jsonb,
        'assertions', '{}'::jsonb,
        'canComposeAutomatically', false,
        'omittedSections', to_jsonb(ARRAY['legacy_automatic_evidence_quarantined']::text[])
    )
WHERE EXISTS (
    SELECT 1
    FROM enrichment_evidence evidence
    WHERE evidence.run_id = run.id
      AND (
          (
              evidence.source_type = 'client_authorized'
              AND evidence.source_reference LIKE 'local-fixture:%'
              AND evidence.authorization_reference LIKE 'validated-local-source:%'
          )
          OR (
              evidence.source_type = 'official_website'
              AND evidence.extractor_version = 'website-presence/1.0'
          )
      )
);

UPDATE previews preview
SET status = 'superseded',
    updated_at = now()
WHERE preview.status IN ('draft', 'ready', 'approved')
  AND EXISTS (
      SELECT 1
      FROM enrichment_evidence evidence
      WHERE evidence.run_id = preview.enrichment_run_id
        AND (
            (
                evidence.source_type = 'client_authorized'
                AND evidence.source_reference LIKE 'local-fixture:%'
                AND evidence.authorization_reference LIKE 'validated-local-source:%'
            )
            OR (
                evidence.source_type = 'official_website'
                AND evidence.extractor_version = 'website-presence/1.0'
            )
        )
  );

UPDATE enrichment_evidence evidence
SET source_type = CASE
        WHEN EXISTS (
            SELECT 1
            FROM data_sources source
            WHERE source.business_id = evidence.business_id
              AND source.source_type = 'manual_validated'
        ) THEN 'validated_fixture'
        ELSE 'legacy_unverified'
    END,
    source_reference = CASE
        WHEN EXISTS (
            SELECT 1
            FROM data_sources source
            WHERE source.business_id = evidence.business_id
              AND source.source_type = 'manual_validated'
        ) THEN 'validated-fixture:' || evidence.business_id::text
        ELSE 'legacy-unverified:' || evidence.run_id::text
    END,
    confidence = CASE
        WHEN EXISTS (
            SELECT 1
            FROM data_sources source
            WHERE source.business_id = evidence.business_id
              AND source.source_type = 'manual_validated'
        ) THEN confidence
        ELSE 'blocked'
    END,
    authorization_reference = NULL,
    authorized_at = NULL,
    attribution = NULL,
    license_reference = NULL
WHERE evidence.source_type = 'client_authorized'
  AND evidence.source_reference LIKE 'local-fixture:%'
  AND evidence.authorization_reference LIKE 'validated-local-source:%';

UPDATE enrichment_evidence evidence
SET source_type = 'observed_website',
    confidence = 'low',
    attribution = NULL,
    license_reference = NULL,
    authorization_reference = NULL,
    authorized_at = NULL
WHERE evidence.source_type = 'official_website'
  AND evidence.extractor_version = 'website-presence/1.0';

ALTER TABLE enrichment_evidence
    ADD CONSTRAINT enrichment_evidence_id_run_business_field_unique
        UNIQUE (id, run_id, business_id, field_key),
    DROP CONSTRAINT IF EXISTS enrichment_evidence_run_business_fkey;

ALTER TABLE enrichment_evidence
    ADD CONSTRAINT enrichment_evidence_run_business_fkey
        FOREIGN KEY (run_id, business_id)
        REFERENCES enrichment_runs (id, business_id)
        ON DELETE CASCADE;

ALTER TABLE enrichment_resolved_fields
    ADD COLUMN IF NOT EXISTS business_id uuid;

UPDATE enrichment_resolved_fields field
SET business_id = run.business_id
FROM enrichment_runs run
WHERE field.run_id = run.id
  AND field.business_id IS NULL;

ALTER TABLE enrichment_resolved_fields
    ALTER COLUMN business_id SET NOT NULL,
    DROP CONSTRAINT IF EXISTS enrichment_resolved_id_run_business_field_unique;

ALTER TABLE enrichment_resolved_fields
    ADD CONSTRAINT enrichment_resolved_id_run_business_field_unique
        UNIQUE (id, run_id, business_id, field_key),
    DROP CONSTRAINT IF EXISTS enrichment_resolved_run_business_fkey;

ALTER TABLE enrichment_resolved_fields
    ADD CONSTRAINT enrichment_resolved_run_business_fkey
        FOREIGN KEY (run_id, business_id)
        REFERENCES enrichment_runs (id, business_id)
        ON DELETE CASCADE;

ALTER TABLE enrichment_field_provenance
    ADD COLUMN IF NOT EXISTS run_id uuid,
    ADD COLUMN IF NOT EXISTS business_id uuid,
    ADD COLUMN IF NOT EXISTS field_key text;

UPDATE enrichment_field_provenance provenance
SET run_id = field.run_id,
    business_id = field.business_id,
    field_key = field.field_key
FROM enrichment_resolved_fields field
WHERE provenance.resolved_field_id = field.id
  AND (
      provenance.run_id IS NULL
      OR provenance.business_id IS NULL
      OR provenance.field_key IS NULL
  );

ALTER TABLE enrichment_field_provenance
    ALTER COLUMN run_id SET NOT NULL,
    ALTER COLUMN business_id SET NOT NULL,
    ALTER COLUMN field_key SET NOT NULL,
    DROP CONSTRAINT IF EXISTS enrichment_provenance_resolved_scope_fkey,
    DROP CONSTRAINT IF EXISTS enrichment_provenance_evidence_scope_fkey;

ALTER TABLE enrichment_field_provenance
    ADD CONSTRAINT enrichment_provenance_resolved_scope_fkey
        FOREIGN KEY (resolved_field_id, run_id, business_id, field_key)
        REFERENCES enrichment_resolved_fields (id, run_id, business_id, field_key)
        ON DELETE CASCADE,
    ADD CONSTRAINT enrichment_provenance_evidence_scope_fkey
        FOREIGN KEY (evidence_id, run_id, business_id, field_key)
        REFERENCES enrichment_evidence (id, run_id, business_id, field_key)
        ON DELETE CASCADE;

CREATE INDEX IF NOT EXISTS idx_enrichment_provenance_run_business_field
    ON enrichment_field_provenance (run_id, business_id, field_key);

ALTER TABLE enrichment_evidence
    DROP CONSTRAINT IF EXISTS enrichment_evidence_source_allowed,
    DROP CONSTRAINT IF EXISTS enrichment_evidence_source_field_allowed,
    DROP CONSTRAINT IF EXISTS enrichment_evidence_provider_metadata_canonical,
    DROP CONSTRAINT IF EXISTS enrichment_evidence_no_restricted_personal_data,
    DROP CONSTRAINT IF EXISTS enrichment_evidence_optional_metadata_lengths;

ALTER TABLE enrichment_evidence
    ADD CONSTRAINT enrichment_evidence_source_allowed
        CHECK (source_type IN (
            'cnpj_open_data',
            'official_website',
            'observed_website',
            'openstreetmap',
            'client_authorized',
            'validated_fixture',
            'legacy_unverified',
            'google_places'
        )),
    ADD CONSTRAINT enrichment_evidence_source_field_allowed
        CHECK (
            (source_type = 'cnpj_open_data' AND field_key IN (
                'business_name', 'legal_name', 'segment', 'location', 'city',
                'state', 'registration_status'
            ))
            OR (source_type = 'official_website' AND field_key IN (
                'business_name', 'segment', 'location', 'city', 'state',
                'website', 'description', 'services', 'opening_hours', 'tagline'
            ))
            OR (source_type = 'observed_website' AND field_key = 'website')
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
            OR (source_type = 'validated_fixture' AND field_key IN (
                'business_name', 'legal_name', 'segment', 'location', 'city', 'state'
            ))
            OR (source_type = 'legacy_unverified' AND field_key IN (
                'business_name', 'legal_name', 'segment', 'location', 'city', 'state'
            ))
            OR (source_type = 'google_places' AND field_key = 'google_place_match')
        ),
    ADD CONSTRAINT enrichment_evidence_optional_metadata_lengths
        CHECK (
            (attribution IS NULL OR length(trim(attribution)) <= 200)
            AND (license_reference IS NULL OR length(trim(license_reference)) <= 500)
            AND (authorization_reference IS NULL OR length(trim(authorization_reference)) <= 500)
        ),
    ADD CONSTRAINT enrichment_evidence_provider_metadata_canonical
        CHECK (
            (
                source_type = 'cnpj_open_data'
                AND source_reference ~ '^https://arquivos[.]receitafederal[.]gov[.]br/(dados/cnpj|cnpj)/dados_abertos_cnpj/[0-9]{4}-[0-9]{2}/?$'
                AND attribution IS NULL
                AND license_reference IS NULL
                AND authorization_reference IS NULL
                AND authorized_at IS NULL
            )
            OR (
                source_type = 'official_website'
                AND source_reference ~* '^https?://[^/@[:space:]]+[.][^/@[:space:]]+'
                AND attribution IS NULL
                AND license_reference IS NULL
                AND authorization_reference IS NULL
                AND authorized_at IS NULL
            )
            OR (
                source_type = 'observed_website'
                AND source_reference ~* '^https?://[^/@[:space:]]+[.][^/@[:space:]]+'
                AND jsonb_typeof(value) = 'string'
                AND value #>> '{}' = source_reference
                AND confidence IN ('low', 'blocked')
                AND attribution IS NULL
                AND license_reference IS NULL
                AND authorization_reference IS NULL
                AND authorized_at IS NULL
            )
            OR (
                source_type = 'openstreetmap'
                AND attribution = '© OpenStreetMap contributors'
                AND trim(license_reference) IN (
                    'https://www.openstreetmap.org/copyright',
                    'https://www.openstreetmap.org/copyright/'
                )
                AND authorization_reference IS NULL
                AND authorized_at IS NULL
            )
            OR (
                source_type = 'client_authorized'
                AND (
                    source_reference ~* '^https?://[^/@[:space:]]+[.][^/@[:space:]]+'
                    OR (
                        length(source_reference) <= 500
                        AND source_reference ~ '^client-submission://[A-Za-z0-9][A-Za-z0-9._~:/?&=%+-]*$'
                    )
                )
                AND attribution IS NULL
            )
            OR (
                source_type = 'validated_fixture'
                AND source_reference = 'validated-fixture:' || business_id::text
                AND confidence IN ('high', 'medium')
                AND attribution IS NULL
                AND license_reference IS NULL
                AND authorization_reference IS NULL
                AND authorized_at IS NULL
            )
            OR (
                source_type = 'legacy_unverified'
                AND source_reference = 'legacy-unverified:' || run_id::text
                AND confidence = 'blocked'
                AND attribution IS NULL
                AND license_reference IS NULL
                AND authorization_reference IS NULL
                AND authorized_at IS NULL
            )
            OR (
                source_type = 'google_places'
                AND length(source_reference) BETWEEN 1 AND 300
                AND source_reference ~ '^[A-Za-z0-9_-]+$'
                AND source_reference = COALESCE(value ->> 'place_id', value ->> 'placeId')
                AND NOT (value ? 'place_id' AND value ? 'placeId'
                    AND value ->> 'place_id' IS DISTINCT FROM value ->> 'placeId')
                AND attribution = 'Google Maps'
                AND license_reference IS NULL
                AND authorization_reference IS NULL
                AND authorized_at IS NULL
            )
        ),
    ADD CONSTRAINT enrichment_evidence_no_restricted_personal_data
        CHECK (
            (source_type = 'google_places' OR NOT vitrineflow_contains_restricted_personal_data(source_reference))
            AND NOT vitrineflow_contains_restricted_personal_data(COALESCE(attribution, ''))
            AND NOT vitrineflow_contains_restricted_personal_data(COALESCE(license_reference, ''))
            AND NOT vitrineflow_contains_restricted_personal_data(COALESCE(authorization_reference, ''))
            AND (source_type = 'google_places' OR NOT vitrineflow_contains_restricted_personal_data(value::text))
        );

CREATE OR REPLACE FUNCTION vitrineflow_require_validated_fixture_source()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF NEW.source_type = 'validated_fixture' AND NOT EXISTS (
        SELECT 1
        FROM businesses business
        WHERE business.id = NEW.business_id
          AND business.is_fictitious
          AND EXISTS (
              SELECT 1
              FROM data_sources source
              WHERE source.business_id = business.id
                AND source.source_type = 'manual_validated'
          )
    ) THEN
        RAISE EXCEPTION
            'validated_fixture requires a fictitious business with a manual_validated source'
            USING ERRCODE = '23514';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_enrichment_evidence_validated_fixture
    ON enrichment_evidence;

CREATE TRIGGER trg_enrichment_evidence_validated_fixture
BEFORE INSERT OR UPDATE OF source_type, business_id, source_reference
ON enrichment_evidence
FOR EACH ROW
EXECUTE FUNCTION vitrineflow_require_validated_fixture_source();

ALTER TABLE enrichment_resolved_fields
    DROP CONSTRAINT IF EXISTS enrichment_resolved_fields_no_restricted_personal_data;

ALTER TABLE enrichment_resolved_fields
    ADD CONSTRAINT enrichment_resolved_fields_no_restricted_personal_data
        CHECK (value IS NULL OR NOT vitrineflow_contains_restricted_personal_data(value::text));

ALTER TABLE enrichment_runs
    DROP CONSTRAINT IF EXISTS enrichment_runs_draft_no_restricted_personal_data;

ALTER TABLE enrichment_runs
    ADD CONSTRAINT enrichment_runs_draft_no_restricted_personal_data
        CHECK (NOT vitrineflow_contains_restricted_personal_data(draft::text));

ALTER TABLE previews
    DROP CONSTRAINT IF EXISTS previews_enrichment_run_id_fkey,
    DROP CONSTRAINT IF EXISTS previews_enrichment_run_business_fkey;

ALTER TABLE previews
    ADD CONSTRAINT previews_enrichment_run_business_fkey
        FOREIGN KEY (enrichment_run_id, business_id)
        REFERENCES enrichment_runs (id, business_id)
        ON DELETE SET NULL (enrichment_run_id);

CREATE INDEX IF NOT EXISTS idx_previews_enrichment_run_business
    ON previews (enrichment_run_id, business_id)
    WHERE enrichment_run_id IS NOT NULL;
