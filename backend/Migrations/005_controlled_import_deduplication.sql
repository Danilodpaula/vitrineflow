ALTER TABLE businesses
    ADD COLUMN IF NOT EXISTS normalized_name text,
    ADD COLUMN IF NOT EXISTS normalized_segment text,
    ADD COLUMN IF NOT EXISTS normalized_city text,
    ADD COLUMN IF NOT EXISTS normalized_state text;

UPDATE businesses
SET
    normalized_name = trim(regexp_replace(translate(
        lower(display_name),
        'áàâãäéèêëíìîïóòôõöúùûüç',
        'aaaaaeeeeiiiiooooouuuuc'
    ), '[^a-z0-9]+', ' ', 'g')),
    normalized_segment = trim(regexp_replace(translate(
        lower(segment),
        'áàâãäéèêëíìîïóòôõöúùûüç',
        'aaaaaeeeeiiiiooooouuuuc'
    ), '[^a-z0-9]+', ' ', 'g')),
    normalized_city = trim(regexp_replace(translate(
        lower(city),
        'áàâãäéèêëíìîïóòôõöúùûüç',
        'aaaaaeeeeiiiiooooouuuuc'
    ), '[^a-z0-9]+', ' ', 'g')),
    normalized_state = trim(regexp_replace(translate(
        lower(state),
        'áàâãäéèêëíìîïóòôõöúùûüç',
        'aaaaaeeeeiiiiooooouuuuc'
    ), '[^a-z0-9]+', ' ', 'g'))
WHERE normalized_name IS NULL
   OR normalized_segment IS NULL
   OR normalized_city IS NULL
   OR normalized_state IS NULL;

ALTER TABLE businesses
    ALTER COLUMN normalized_name SET NOT NULL,
    ALTER COLUMN normalized_segment SET NOT NULL,
    ALTER COLUMN normalized_city SET NOT NULL,
    ALTER COLUMN normalized_state SET NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS idx_businesses_normalized_identity
    ON businesses (
        normalized_name,
        normalized_segment,
        normalized_city,
        normalized_state,
        is_fictitious
    );

ALTER TABLE data_sources
    ADD COLUMN IF NOT EXISTS external_id text;

CREATE UNIQUE INDEX IF NOT EXISTS idx_data_sources_external_identity
    ON data_sources (source_type, external_id)
    WHERE external_id IS NOT NULL;
