using Npgsql;

public sealed record ApiError(string Code, string Message, IReadOnlyList<string> Details);

public sealed record MigrationStatus(string Version, string Description, DateTime AppliedAt);

public sealed record MigrationApplicationResult(
    string Version,
    string Description,
    bool Applied,
    DateTime AppliedAt);

public sealed record CreateTestBusinessRequest(
    string DisplayName,
    string Segment,
    string City,
    string State,
    string SourceName,
    DateOnly? ObtainedAt,
    string? LegalName = null,
    string? SourceUrl = null,
    string? WebsiteUrl = null,
    bool IsFictitious = true,
    string SourceType = BusinessImportPolicy.FictitiousDataset,
    string? ExternalId = null);

public sealed record BusinessSourceResponse(
    Guid Id,
    string SourceName,
    string SourceType,
    string? SourceUrl,
    DateOnly ObtainedAt,
    string Confidence,
    string? ExternalId);

public sealed record BusinessResponse(
    Guid Id,
    string DisplayName,
    string? LegalName,
    string Segment,
    string City,
    string State,
    bool IsFictitious,
    string Status,
    DateTime CreatedAt,
    BusinessSourceResponse Source);

public enum BusinessReadScope
{
    All,
    FictitiousOnly
}

public static class BusinessReadScopePolicy
{
    public static bool Includes(BusinessReadScope scope, bool isFictitious) =>
        scope == BusinessReadScope.All || isFictitious;

    public static bool IsFictitiousOnly(BusinessReadScope scope) =>
        scope == BusinessReadScope.FictitiousOnly;
}

public static class DatabaseConnection
{
    public static string GetConnectionString(IConfiguration configuration)
    {
        var password = configuration["Database:Password"];
        if (!string.IsNullOrWhiteSpace(password))
        {
            return new NpgsqlConnectionStringBuilder
            {
                Host = configuration["Database:Host"] ?? "postgres",
                Port = configuration.GetValue("Database:Port", 5432),
                Database = configuration["Database:Name"] ?? "vitrineflow",
                Username = configuration["Database:Username"] ?? "vitrineflow_app",
                Password = password,
                Pooling = true,
                Timeout = 15,
                CommandTimeout = 30
            }.ConnectionString;
        }

        var connectionString = configuration.GetConnectionString("DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Database connection string is not configured.");
        }

        return connectionString;
    }

    public static async Task<NpgsqlConnection> OpenAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(GetConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}

public static class DatabaseMigrator
{
    public static async Task<IReadOnlyList<MigrationApplicationResult>> ApplyAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var migrations = GetMigrationFiles();
        var results = new List<MigrationApplicationResult>();

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await EnsureMigrationTableAsync(connection, cancellationToken);

        foreach (var migration in migrations)
        {
            var appliedAt = await GetAppliedAtAsync(connection, migration.Version, cancellationToken);

            if (appliedAt is not null)
            {
                results.Add(new MigrationApplicationResult(
                    migration.Version,
                    migration.Description,
                    Applied: false,
                    appliedAt.Value));
                continue;
            }

            var sql = await File.ReadAllTextAsync(migration.Path, cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var command = new NpgsqlCommand(sql, connection, transaction))
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            var now = DateTime.UtcNow;
            await using (var command = new NpgsqlCommand(
                """
                INSERT INTO schema_migrations (version, description, applied_at)
                VALUES (@version, @description, @appliedAt)
                ON CONFLICT (version) DO NOTHING;
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("version", migration.Version);
                command.Parameters.AddWithValue("description", migration.Description);
                command.Parameters.AddWithValue("appliedAt", now);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            results.Add(new MigrationApplicationResult(
                migration.Version,
                migration.Description,
                Applied: true,
                now));
        }

        return results;
    }

    public static async Task<IReadOnlyList<MigrationStatus>> ListAppliedAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await EnsureMigrationTableAsync(connection, cancellationToken);

        await using var command = new NpgsqlCommand(
            """
            SELECT version, description, applied_at
            FROM schema_migrations
            ORDER BY version;
            """,
            connection);

        var results = new List<MigrationStatus>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new MigrationStatus(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetDateTime(2)));
        }

        return results;
    }

    private static IReadOnlyList<MigrationFile> GetMigrationFiles()
    {
        var migrationsPath = Path.Combine(AppContext.BaseDirectory, "Migrations");

        if (!Directory.Exists(migrationsPath))
        {
            throw new DirectoryNotFoundException($"Migration directory not found: {migrationsPath}");
        }

        return Directory
            .GetFiles(migrationsPath, "*.sql")
            .Order(StringComparer.Ordinal)
            .Select(path =>
            {
                var fileName = Path.GetFileNameWithoutExtension(path);
                var separatorIndex = fileName.IndexOf('_', StringComparison.Ordinal);
                var version = separatorIndex > 0 ? fileName[..separatorIndex] : fileName;
                var description = separatorIndex > 0
                    ? fileName[(separatorIndex + 1)..].Replace('_', ' ')
                    : fileName;

                return new MigrationFile(path, version, description);
            })
            .ToArray();
    }

    private static async Task EnsureMigrationTableAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version text PRIMARY KEY,
                description text NOT NULL,
                applied_at timestamptz NOT NULL DEFAULT now()
            );
            """,
            connection);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<DateTime?> GetAppliedAtAsync(
        NpgsqlConnection connection,
        string version,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT applied_at FROM schema_migrations WHERE version = @version;",
            connection);
        command.Parameters.AddWithValue("version", version);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is DateTime appliedAt ? appliedAt : null;
    }

    private sealed record MigrationFile(string Path, string Version, string Description);
}

public static class BusinessRepository
{
    public static async Task<IResult> CreateTestBusinessAsync(
        IConfiguration configuration,
        CreateTestBusinessRequest request,
        CancellationToken cancellationToken,
        bool allowOfficialRealSource = false)
    {
        var validationErrors = BusinessImportPolicy.Validate(request, allowOfficialRealSource);

        if (validationErrors.Count > 0)
        {
            return Results.BadRequest(new ApiError(
                "validation_failed",
                "The business could not be imported because required fields are missing or invalid.",
                validationErrors));
        }

        var normalized = BusinessImportPolicy.Normalize(request);
        var sourceConfidence = BusinessImportPolicy.ConfidenceFor(normalized.SourceType);

        if (await ContactOperationsRepository.IsSuppressedIdentityAsync(
            configuration,
            normalized,
            cancellationToken))
        {
            return Results.Conflict(new ApiError(
                "business_blocked",
                "The normalized business identity is on the operational suppression list.",
                new[] { "The record cannot be imported or approached again." }));
        }

        var existingMatch = await FindBusinessMatchAsync(
            configuration,
            normalized,
            cancellationToken);
        if (existingMatch is not null)
        {
            if (existingMatch.ConflictReason is not null)
            {
                await RecordImportConflictAsync(
                    configuration,
                    existingMatch.BusinessId,
                    normalized,
                    existingMatch.ConflictReason,
                    cancellationToken);
                return Results.Conflict(new ApiError(
                    "business_import_conflict",
                    "The provided source identity conflicts with an existing business.",
                    new[] { existingMatch.ConflictReason }));
            }

            return await UpdateExistingImportAsync(
                configuration,
                existingMatch.BusinessId,
                existingMatch.MatchKind,
                normalized,
                sourceConfidence,
                cancellationToken);
        }

        var businessId = Guid.NewGuid();
        var sourceId = Guid.NewGuid();
        var auditId = Guid.NewGuid();

        try
        {
            await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            await using (var command = new NpgsqlCommand(
                """
                INSERT INTO businesses (
                    id,
                    display_name,
                    legal_name,
                    segment,
                    city,
                    state,
                    normalized_name,
                    normalized_segment,
                    normalized_city,
                    normalized_state,
                    is_fictitious,
                    status
                )
                VALUES (
                    @id,
                    @displayName,
                    @legalName,
                    @segment,
                    @city,
                    @state,
                    @normalizedName,
                    @normalizedSegment,
                    @normalizedCity,
                    @normalizedState,
                    @isFictitious,
                    @status
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("id", businessId);
                command.Parameters.AddWithValue("displayName", normalized.DisplayName);
                command.Parameters.AddWithValue("legalName", ToDbValue(normalized.LegalName));
                command.Parameters.AddWithValue("segment", normalized.Segment);
                command.Parameters.AddWithValue("city", normalized.City);
                command.Parameters.AddWithValue("state", normalized.State);
                command.Parameters.AddWithValue("normalizedName", normalized.NormalizedName);
                command.Parameters.AddWithValue("normalizedSegment", normalized.NormalizedSegment);
                command.Parameters.AddWithValue("normalizedCity", normalized.NormalizedCity);
                command.Parameters.AddWithValue("normalizedState", normalized.NormalizedState);
                command.Parameters.AddWithValue("isFictitious", normalized.IsFictitious);
                command.Parameters.AddWithValue(
                    "status",
                    normalized.IsFictitious ? "test_record" : "imported_record");
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var command = new NpgsqlCommand(
                """
                INSERT INTO data_sources (
                    id,
                    business_id,
                    source_name,
                    source_type,
                    source_url,
                    obtained_at,
                    confidence,
                    external_id
                )
                VALUES (
                    @id,
                    @businessId,
                    @sourceName,
                    @sourceType,
                    @sourceUrl,
                    @obtainedAt,
                    @confidence,
                    @externalId
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("id", sourceId);
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("sourceName", normalized.SourceName);
                command.Parameters.AddWithValue("sourceType", normalized.SourceType);
                command.Parameters.AddWithValue("sourceUrl", ToDbValue(normalized.SourceUrl));
                command.Parameters.AddWithValue("obtainedAt", normalized.ObtainedAt);
                command.Parameters.AddWithValue("confidence", sourceConfidence);
                command.Parameters.AddWithValue("externalId", ToDbValue(normalized.ExternalId));
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            if (normalized.WebsiteUrl is not null)
            {
                await using var command = new NpgsqlCommand(
                    """
                    INSERT INTO website_checks (
                        id,
                        business_id,
                        website_url,
                        status,
                        mobile_status,
                        notes
                    )
                    VALUES (
                        @id,
                        @businessId,
                        @websiteUrl,
                        'pending',
                        'not_checked',
                        'Fictitious local test record only.'
                    );
                    """,
                    connection,
                    transaction);
                command.Parameters.AddWithValue("id", Guid.NewGuid());
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("websiteUrl", normalized.WebsiteUrl);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var command = new NpgsqlCommand(
                """
                INSERT INTO audit_logs (
                    id,
                    entity_type,
                    entity_id,
                    action,
                    actor,
                    details
                )
                VALUES (
                    @id,
                    'business',
                    @businessId,
                    @action,
                    'local-api',
                    jsonb_build_object(
                        'source_name', @sourceName,
                        'source_type', @sourceType,
                        'external_id', @externalId,
                        'obtained_at', @obtainedAt::text,
                        'is_fictitious', @isFictitious
                    )
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("id", auditId);
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("sourceName", normalized.SourceName);
                command.Parameters.AddWithValue("sourceType", normalized.SourceType);
                command.Parameters.AddWithValue("externalId", ToDbValue(normalized.ExternalId));
                command.Parameters.AddWithValue("obtainedAt", normalized.ObtainedAt);
                command.Parameters.AddWithValue(
                    "action",
                    normalized.IsFictitious ? "test_business_created" : "official_business_imported");
                command.Parameters.AddWithValue("isFictitious", normalized.IsFictitious);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            var business = await FindBusinessByIdAsync(
                configuration,
                businessId,
                BusinessReadScope.All,
                cancellationToken);
            var location = normalized.IsFictitious
                ? $"/test-businesses/{businessId}"
                : $"/businesses/{businessId}";
            return Results.Created(location, business);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            var raceMatch = await FindBusinessMatchAsync(
                configuration,
                normalized,
                cancellationToken);

            if (raceMatch is null)
            {
                return Results.Conflict(new ApiError(
                    "business_import_conflict",
                    "A normalized business or source identity already exists but could not be reconciled.",
                    new[] { exception.ConstraintName ?? "Unique import identity." }));
            }

            if (raceMatch.ConflictReason is not null)
            {
                await RecordImportConflictAsync(
                    configuration,
                    raceMatch.BusinessId,
                    normalized,
                    raceMatch.ConflictReason,
                    cancellationToken);
                return Results.Conflict(new ApiError(
                    "business_import_conflict",
                    "The provided source identity conflicts with an existing business.",
                    new[] { raceMatch.ConflictReason }));
            }

            return await UpdateExistingImportAsync(
                configuration,
                raceMatch.BusinessId,
                raceMatch.MatchKind,
                normalized,
                sourceConfidence,
                cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return Results.Problem(
                title: "Database schema is not ready",
                detail: "Apply the initial migration before creating test businesses.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    public static async Task<IResult> GetTestBusinessAsync(
        IConfiguration configuration,
        Guid id,
        CancellationToken cancellationToken) =>
        await GetBusinessByScopeAsync(
            configuration,
            id,
            BusinessReadScope.FictitiousOnly,
            cancellationToken);

    public static async Task<IResult> GetBusinessAsync(
        IConfiguration configuration,
        Guid id,
        CancellationToken cancellationToken) =>
        await GetBusinessByScopeAsync(
            configuration,
            id,
            BusinessReadScope.All,
            cancellationToken);

    private static async Task<IResult> GetBusinessByScopeAsync(
        IConfiguration configuration,
        Guid id,
        BusinessReadScope scope,
        CancellationToken cancellationToken)
    {
        try
        {
            var business = await FindBusinessByIdAsync(configuration, id, scope, cancellationToken);

            if (business is null)
            {
                return Results.NotFound(new ApiError(
                    "business_not_found",
                    scope == BusinessReadScope.FictitiousOnly
                        ? "No fictitious test business was found for the provided id."
                        : "No business was found for the provided id.",
                    new[] { $"Business id: {id}" }));
            }

            return Results.Ok(business);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return Results.Problem(
                title: "Database schema is not ready",
                detail: "Apply the initial migration before querying businesses.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<BusinessImportMatch?> FindBusinessMatchAsync(
        IConfiguration configuration,
        NormalizedBusinessImport import,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);

        if (import.ExternalId is not null)
        {
            await using var externalCommand = new NpgsqlCommand(
                """
                SELECT
                    b.id,
                    b.normalized_name,
                    b.normalized_city,
                    b.normalized_state
                FROM data_sources source
                INNER JOIN businesses b ON b.id = source.business_id
                WHERE source.source_type = @sourceType
                  AND source.external_id = @externalId
                LIMIT 1;
                """,
                connection);
            externalCommand.Parameters.AddWithValue("sourceType", import.SourceType);
            externalCommand.Parameters.AddWithValue("externalId", import.ExternalId);

            await using var reader = await externalCommand.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var conflictingIdentity =
                    reader.GetString(1) != import.NormalizedName
                    && (reader.GetString(2) != import.NormalizedCity
                        || reader.GetString(3) != import.NormalizedState);

                return new BusinessImportMatch(
                    reader.GetGuid(0),
                    "source_external_id",
                    conflictingIdentity
                        ? "The same sourceType/externalId points to a different name and locality."
                        : null);
            }
        }

        await using var command = new NpgsqlCommand(
            """
            SELECT id
            FROM businesses
            WHERE normalized_name = @normalizedName
              AND normalized_segment = @normalizedSegment
              AND normalized_city = @normalizedCity
              AND normalized_state = @normalizedState
              AND is_fictitious = @isFictitious
            LIMIT 1;
            """,
            connection);
        command.Parameters.AddWithValue("normalizedName", import.NormalizedName);
        command.Parameters.AddWithValue("normalizedSegment", import.NormalizedSegment);
        command.Parameters.AddWithValue("normalizedCity", import.NormalizedCity);
        command.Parameters.AddWithValue("normalizedState", import.NormalizedState);
        command.Parameters.AddWithValue("isFictitious", import.IsFictitious);
        var result = await command.ExecuteScalarAsync(cancellationToken);

        return result is Guid businessId
            ? new BusinessImportMatch(businessId, "normalized_business_identity", null)
            : null;
    }

    private static async Task<IResult> UpdateExistingImportAsync(
        IConfiguration configuration,
        Guid businessId,
        string matchKind,
        NormalizedBusinessImport import,
        string sourceConfidence,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            await using (var command = new NpgsqlCommand(
                """
                SELECT business.status = 'blocked' OR EXISTS (
                    SELECT 1
                    FROM blocklist_entries blocked
                    WHERE blocked.business_id = business.id
                )
                FROM businesses business
                WHERE business.id = @businessId
                FOR UPDATE;
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("businessId", businessId);
                var isBlocked = (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
                if (isBlocked)
                {
                    return ContactOperationsRepository.BlockedResult(businessId);
                }
            }

            await using (var command = new NpgsqlCommand(
                """
                UPDATE businesses
                SET
                    display_name = @displayName,
                    legal_name = COALESCE(@legalName, legal_name),
                    segment = @segment,
                    city = @city,
                    state = @state,
                    normalized_name = @normalizedName,
                    normalized_segment = @normalizedSegment,
                    normalized_city = @normalizedCity,
                    normalized_state = @normalizedState,
                    updated_at = now()
                WHERE id = @businessId;
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("displayName", import.DisplayName);
                command.Parameters.AddWithValue("legalName", ToDbValue(import.LegalName));
                command.Parameters.AddWithValue("segment", import.Segment);
                command.Parameters.AddWithValue("city", import.City);
                command.Parameters.AddWithValue("state", import.State);
                command.Parameters.AddWithValue("normalizedName", import.NormalizedName);
                command.Parameters.AddWithValue("normalizedSegment", import.NormalizedSegment);
                command.Parameters.AddWithValue("normalizedCity", import.NormalizedCity);
                command.Parameters.AddWithValue("normalizedState", import.NormalizedState);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            Guid? sourceId = null;
            await using (var findSource = new NpgsqlCommand(
                """
                SELECT id
                FROM data_sources
                WHERE business_id = @businessId
                  AND source_type = @sourceType
                  AND (
                    (@externalId::text IS NOT NULL AND external_id = @externalId::text)
                    OR (@externalId::text IS NULL AND external_id IS NULL AND source_name = @sourceName)
                  )
                ORDER BY created_at DESC
                LIMIT 1;
                """,
                connection,
                transaction))
            {
                findSource.Parameters.AddWithValue("businessId", businessId);
                findSource.Parameters.AddWithValue("sourceType", import.SourceType);
                findSource.Parameters.AddWithValue("externalId", ToDbValue(import.ExternalId));
                findSource.Parameters.AddWithValue("sourceName", import.SourceName);
                var result = await findSource.ExecuteScalarAsync(cancellationToken);
                sourceId = result is Guid id ? id : null;
            }

            if (sourceId is null)
            {
                await using var insertSource = new NpgsqlCommand(
                    """
                    INSERT INTO data_sources (
                        id, business_id, source_name, source_type, source_url,
                        obtained_at, confidence, external_id
                    )
                    VALUES (
                        @id, @businessId, @sourceName, @sourceType, @sourceUrl,
                        @obtainedAt, @confidence, @externalId
                    );
                    """,
                    connection,
                    transaction);
                insertSource.Parameters.AddWithValue("id", Guid.NewGuid());
                insertSource.Parameters.AddWithValue("businessId", businessId);
                insertSource.Parameters.AddWithValue("sourceName", import.SourceName);
                insertSource.Parameters.AddWithValue("sourceType", import.SourceType);
                insertSource.Parameters.AddWithValue("sourceUrl", ToDbValue(import.SourceUrl));
                insertSource.Parameters.AddWithValue("obtainedAt", import.ObtainedAt);
                insertSource.Parameters.AddWithValue("confidence", sourceConfidence);
                insertSource.Parameters.AddWithValue("externalId", ToDbValue(import.ExternalId));
                await insertSource.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                await using var updateSource = new NpgsqlCommand(
                    """
                    UPDATE data_sources
                    SET
                        source_name = @sourceName,
                        source_url = @sourceUrl,
                        obtained_at = @obtainedAt,
                        confidence = @confidence
                    WHERE id = @sourceId;
                    """,
                    connection,
                    transaction);
                updateSource.Parameters.AddWithValue("sourceId", sourceId.Value);
                updateSource.Parameters.AddWithValue("sourceName", import.SourceName);
                updateSource.Parameters.AddWithValue("sourceUrl", ToDbValue(import.SourceUrl));
                updateSource.Parameters.AddWithValue("obtainedAt", import.ObtainedAt);
                updateSource.Parameters.AddWithValue("confidence", sourceConfidence);
                await updateSource.ExecuteNonQueryAsync(cancellationToken);
            }

            if (import.WebsiteUrl is not null)
            {
                await using var upsertWebsite = new NpgsqlCommand(
                    """
                    WITH updated AS (
                        UPDATE website_checks
                        SET
                            checked_at = now(),
                            website_url = @websiteUrl,
                            status = 'pending',
                            mobile_status = 'not_checked',
                            notes = 'Fictitious local test record only.',
                            source = 'imported',
                            final_url = NULL,
                            http_status_code = NULL,
                            error_code = NULL,
                            error_message = NULL,
                            evidence = '{}'::jsonb,
                            quality_status = 'not_checked',
                            quality_score = NULL,
                            quality_checks = '[]'::jsonb,
                            duration_ms = NULL
                        WHERE id = (
                            SELECT id
                            FROM website_checks
                            WHERE business_id = @businessId
                            ORDER BY checked_at DESC
                            LIMIT 1
                        )
                        RETURNING id
                    )
                    INSERT INTO website_checks (
                        id, business_id, website_url, status, mobile_status, notes
                    )
                    SELECT
                        @id, @businessId, @websiteUrl, 'pending',
                        'not_checked', 'Fictitious local test record only.'
                    WHERE NOT EXISTS (SELECT 1 FROM updated);
                    """,
                    connection,
                    transaction);
                upsertWebsite.Parameters.AddWithValue("id", Guid.NewGuid());
                upsertWebsite.Parameters.AddWithValue("businessId", businessId);
                upsertWebsite.Parameters.AddWithValue("websiteUrl", import.WebsiteUrl);
                await upsertWebsite.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var audit = new NpgsqlCommand(
                """
                INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
                VALUES (
                    @id,
                    'business',
                    @businessId,
                    'controlled_import_updated',
                    'local-api',
                    jsonb_build_object(
                        'match_kind', @matchKind,
                        'source_type', @sourceType,
                        'external_id', @externalId::text
                    )
                );
                """,
                connection,
                transaction))
            {
                audit.Parameters.AddWithValue("id", Guid.NewGuid());
                audit.Parameters.AddWithValue("businessId", businessId);
                audit.Parameters.AddWithValue("matchKind", matchKind);
                audit.Parameters.AddWithValue("sourceType", import.SourceType);
                audit.Parameters.AddWithValue("externalId", ToDbValue(import.ExternalId));
                await audit.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return Results.Ok(await FindBusinessByIdAsync(
                configuration,
                businessId,
                BusinessReadScope.All,
                cancellationToken));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            var reason = $"The update conflicts with constraint {exception.ConstraintName ?? "unknown"}.";
            await RecordImportConflictAsync(
                configuration,
                businessId,
                import,
                reason,
                cancellationToken);
            return Results.Conflict(new ApiError(
                "business_import_conflict",
                "The controlled update would merge two different business identities.",
                new[] { reason }));
        }
    }

    private static async Task RecordImportConflictAsync(
        IConfiguration configuration,
        Guid businessId,
        NormalizedBusinessImport import,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                'controlled_import_conflict',
                'local-api',
                jsonb_build_object(
                    'reason', @reason,
                    'source_type', @sourceType,
                    'external_id', @externalId::text,
                    'normalized_name', @normalizedName,
                    'normalized_city', @normalizedCity,
                    'normalized_state', @normalizedState
                )
            );
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("reason", reason);
        command.Parameters.AddWithValue("sourceType", import.SourceType);
        command.Parameters.AddWithValue("externalId", ToDbValue(import.ExternalId));
        command.Parameters.AddWithValue("normalizedName", import.NormalizedName);
        command.Parameters.AddWithValue("normalizedCity", import.NormalizedCity);
        command.Parameters.AddWithValue("normalizedState", import.NormalizedState);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<IResult> ListTestBusinessesAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken) =>
        await ListBusinessesByScopeAsync(
            configuration,
            BusinessReadScope.FictitiousOnly,
            cancellationToken);

    public static async Task<IResult> ListBusinessesAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken) =>
        await ListBusinessesByScopeAsync(
            configuration,
            BusinessReadScope.All,
            cancellationToken);

    private static async Task<IResult> ListBusinessesByScopeAsync(
        IConfiguration configuration,
        BusinessReadScope scope,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
            await using var command = new NpgsqlCommand(
                """
                SELECT
                    b.id,
                    b.display_name,
                    b.legal_name,
                    b.segment,
                    b.city,
                    b.state,
                    b.is_fictitious,
                    b.status,
                    b.created_at,
                    s.id AS source_id,
                    s.source_name,
                    s.source_type,
                    s.source_url,
                    s.obtained_at,
                    s.confidence,
                    s.external_id
                FROM businesses b
                INNER JOIN LATERAL (
                    SELECT *
                    FROM data_sources ds
                    WHERE ds.business_id = b.id
                    ORDER BY ds.created_at DESC
                    LIMIT 1
                ) s ON true
                WHERE @fictitiousOnly = false OR b.is_fictitious = true
                ORDER BY b.created_at DESC
                LIMIT 100;
                """,
                connection);
            command.Parameters.AddWithValue(
                "fictitiousOnly",
                BusinessReadScopePolicy.IsFictitiousOnly(scope));

            var businesses = new List<BusinessResponse>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                businesses.Add(ReadBusiness(reader));
            }

            return Results.Ok(businesses);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return Results.Problem(
                title: "Database schema is not ready",
                detail: "Apply the initial migration before listing businesses.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<BusinessResponse?> FindBusinessByIdAsync(
        IConfiguration configuration,
        Guid id,
        BusinessReadScope scope,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT
                b.id,
                b.display_name,
                b.legal_name,
                b.segment,
                b.city,
                b.state,
                b.is_fictitious,
                b.status,
                b.created_at,
                s.id AS source_id,
                s.source_name,
                s.source_type,
                s.source_url,
                s.obtained_at,
                s.confidence,
                s.external_id
            FROM businesses b
            INNER JOIN LATERAL (
                SELECT *
                FROM data_sources ds
                WHERE ds.business_id = b.id
                ORDER BY ds.created_at DESC
                LIMIT 1
            ) s ON true
            WHERE b.id = @id
              AND (@fictitiousOnly = false OR b.is_fictitious = true);
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue(
            "fictitiousOnly",
            BusinessReadScopePolicy.IsFictitiousOnly(scope));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return ReadBusiness(reader);
    }

    private static BusinessResponse ReadBusiness(NpgsqlDataReader reader)
    {
        return new BusinessResponse(
            reader.GetGuid(reader.GetOrdinal("id")),
            reader.GetString(reader.GetOrdinal("display_name")),
            GetNullableString(reader, "legal_name"),
            reader.GetString(reader.GetOrdinal("segment")),
            reader.GetString(reader.GetOrdinal("city")),
            reader.GetString(reader.GetOrdinal("state")),
            reader.GetBoolean(reader.GetOrdinal("is_fictitious")),
            reader.GetString(reader.GetOrdinal("status")),
            reader.GetDateTime(reader.GetOrdinal("created_at")),
            new BusinessSourceResponse(
                reader.GetGuid(reader.GetOrdinal("source_id")),
                reader.GetString(reader.GetOrdinal("source_name")),
                reader.GetString(reader.GetOrdinal("source_type")),
                GetNullableString(reader, "source_url"),
                reader.GetFieldValue<DateOnly>(reader.GetOrdinal("obtained_at")),
                reader.GetString(reader.GetOrdinal("confidence")),
                GetNullableString(reader, "external_id")));
    }

    private static string? GetNullableString(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static object ToDbValue(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();
    }

    private sealed record BusinessImportMatch(
        Guid BusinessId,
        string MatchKind,
        string? ConflictReason);
}
