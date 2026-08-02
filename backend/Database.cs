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
    bool IsFictitious = true);

public sealed record BusinessSourceResponse(
    Guid Id,
    string SourceName,
    string SourceType,
    string? SourceUrl,
    DateOnly ObtainedAt,
    string Confidence);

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

public static class DatabaseConnection
{
    public static string GetConnectionString(IConfiguration configuration)
    {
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
        CancellationToken cancellationToken)
    {
        var validationErrors = Validate(request);

        if (validationErrors.Count > 0)
        {
            return Results.BadRequest(new ApiError(
                "validation_failed",
                "The test business could not be created because required fields are missing or invalid.",
                validationErrors));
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
                    true,
                    'test_record'
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("id", businessId);
                command.Parameters.AddWithValue("displayName", request.DisplayName.Trim());
                command.Parameters.AddWithValue("legalName", ToDbValue(request.LegalName));
                command.Parameters.AddWithValue("segment", request.Segment.Trim());
                command.Parameters.AddWithValue("city", request.City.Trim());
                command.Parameters.AddWithValue("state", request.State.Trim().ToUpperInvariant());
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
                    confidence
                )
                VALUES (
                    @id,
                    @businessId,
                    @sourceName,
                    'manual_test',
                    @sourceUrl,
                    @obtainedAt,
                    'manual_test'
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("id", sourceId);
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("sourceName", request.SourceName.Trim());
                command.Parameters.AddWithValue("sourceUrl", ToDbValue(request.SourceUrl));
                command.Parameters.AddWithValue("obtainedAt", request.ObtainedAt!.Value);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            if (!string.IsNullOrWhiteSpace(request.WebsiteUrl))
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
                        'pending_test_check',
                        'not_checked',
                        'Fictitious local test record only.'
                    );
                    """,
                    connection,
                    transaction);
                command.Parameters.AddWithValue("id", Guid.NewGuid());
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("websiteUrl", request.WebsiteUrl.Trim());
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
                    'test_business_created',
                    'local-api',
                    jsonb_build_object(
                        'source_name', @sourceName,
                        'obtained_at', @obtainedAt::text,
                        'is_fictitious', true
                    )
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("id", auditId);
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("sourceName", request.SourceName.Trim());
                command.Parameters.AddWithValue("obtainedAt", request.ObtainedAt!.Value);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            var business = await FindBusinessByIdAsync(configuration, businessId, cancellationToken);
            return Results.Created($"/test-businesses/{businessId}", business);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            var existing = await FindBusinessByIdentityAsync(
                configuration,
                request,
                cancellationToken);

            return existing is null
                ? Results.Conflict(new ApiError(
                    "duplicate_test_business",
                    "A fictitious business with the same identity already exists but could not be loaded.",
                    new[] { "Query the existing records before retrying." }))
                : Results.Ok(existing);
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
        CancellationToken cancellationToken)
    {
        try
        {
            var business = await FindBusinessByIdAsync(configuration, id, cancellationToken);

            if (business is null)
            {
                return Results.NotFound(new ApiError(
                    "test_business_not_found",
                    "No fictitious business was found for the provided id.",
                    new[] { $"Business id: {id}" }));
            }

            return Results.Ok(business);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return Results.Problem(
                title: "Database schema is not ready",
                detail: "Apply the initial migration before querying test businesses.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<BusinessResponse?> FindBusinessByIdentityAsync(
        IConfiguration configuration,
        CreateTestBusinessRequest request,
        CancellationToken cancellationToken)
    {
        Guid? businessId = null;
        await using (var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken))
        await using (var command = new NpgsqlCommand(
            """
            SELECT id
            FROM businesses
            WHERE display_name = @displayName
              AND segment = @segment
              AND city = @city
              AND state = @state
              AND is_fictitious = true
            LIMIT 1;
            """,
            connection))
        {
            command.Parameters.AddWithValue("displayName", request.DisplayName.Trim());
            command.Parameters.AddWithValue("segment", request.Segment.Trim());
            command.Parameters.AddWithValue("city", request.City.Trim());
            command.Parameters.AddWithValue("state", request.State.Trim().ToUpperInvariant());
            var result = await command.ExecuteScalarAsync(cancellationToken);
            businessId = result is Guid id ? id : null;
        }

        return businessId is null
            ? null
            : await FindBusinessByIdAsync(configuration, businessId.Value, cancellationToken);
    }

    public static async Task<IResult> ListTestBusinessesAsync(
        IConfiguration configuration,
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
                    s.confidence
                FROM businesses b
                INNER JOIN LATERAL (
                    SELECT *
                    FROM data_sources ds
                    WHERE ds.business_id = b.id
                    ORDER BY ds.created_at DESC
                    LIMIT 1
                ) s ON true
                WHERE b.is_fictitious = true
                ORDER BY b.created_at DESC
                LIMIT 100;
                """,
                connection);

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
                detail: "Apply the initial migration before listing test businesses.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static IReadOnlyList<string> Validate(CreateTestBusinessRequest request)
    {
        var errors = new List<string>();

        RequireText(request.DisplayName, "displayName", errors);
        RequireText(request.Segment, "segment", errors);
        RequireText(request.City, "city", errors);
        RequireText(request.State, "state", errors);
        RequireText(request.SourceName, "sourceName", errors);

        if (request.ObtainedAt is null)
        {
            errors.Add("obtainedAt is required.");
        }
        else if (request.ObtainedAt.Value > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            errors.Add("obtainedAt cannot be in the future.");
        }

        if (!request.IsFictitious)
        {
            errors.Add("Only fictitious local test records can be created by this endpoint.");
        }

        return errors;
    }

    private static void RequireText(string value, string fieldName, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
        }
    }

    private static async Task<BusinessResponse?> FindBusinessByIdAsync(
        IConfiguration configuration,
        Guid id,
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
                s.confidence
            FROM businesses b
            INNER JOIN LATERAL (
                SELECT *
                FROM data_sources ds
                WHERE ds.business_id = b.id
                ORDER BY ds.created_at DESC
                LIMIT 1
            ) s ON true
            WHERE b.id = @id
              AND b.is_fictitious = true;
            """,
            connection);
        command.Parameters.AddWithValue("id", id);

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
                reader.GetString(reader.GetOrdinal("confidence"))));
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
}
