using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Npgsql;

public sealed record CheckWebsiteRequest(string? WebsiteUrl = null);

public sealed record WebsitePresenceResponse(
    Guid BusinessId,
    string BusinessName,
    string? WebsiteUrl,
    string? FinalUrl,
    string Status,
    string Source,
    int? HttpStatusCode,
    string? ErrorCode,
    string? ErrorMessage,
    IReadOnlyDictionary<string, object?> Evidence,
    string MobileStatus,
    string QualityStatus,
    int? QualityScore,
    IReadOnlyList<WebsiteQualityCheck> QualityChecks,
    int? DurationMs,
    DateTime? CheckedAt);

public sealed record WebsiteProbeResult(
    string WebsiteUrl,
    string? FinalUrl,
    string Status,
    int? HttpStatusCode,
    string? ErrorCode,
    string? ErrorMessage,
    IReadOnlyDictionary<string, object?> Evidence,
    int DurationMs,
    WebsiteQualityAssessment Quality);

public static class WebsitePresencePolicy
{
    public const int MaximumUrlLength = 2048;

    public static bool TryNormalizeWebsiteUrl(
        string? value,
        out Uri? uri,
        out string? errorCode,
        out string? errorMessage)
    {
        uri = null;
        errorCode = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            errorCode = "website_not_provided";
            errorMessage = "No website URL is available for this business.";
            return false;
        }

        var normalized = value.Trim();
        if (normalized.Length > MaximumUrlLength)
        {
            errorCode = "url_too_long";
            errorMessage = $"The website URL must contain at most {MaximumUrlLength} characters.";
            return false;
        }

        if (!normalized.Contains("://", StringComparison.Ordinal))
        {
            normalized = $"https://{normalized}";
        }

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var parsed)
            || parsed.Scheme is not ("http" or "https")
            || string.IsNullOrWhiteSpace(parsed.Host))
        {
            errorCode = "invalid_url";
            errorMessage = "The website URL must be a valid HTTP or HTTPS address.";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            errorCode = "credentials_not_allowed";
            errorMessage = "Website URLs containing embedded credentials are not allowed.";
            return false;
        }

        uri = new UriBuilder(parsed) { Fragment = string.Empty }.Uri;
        return true;
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.IPv6None))
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] switch
            {
                0 or 10 or 127 => false,
                100 when bytes[1] is >= 64 and <= 127 => false,
                169 when bytes[1] == 254 => false,
                172 when bytes[1] is >= 16 and <= 31 => false,
                192 when bytes[1] == 168 => false,
                192 when bytes[1] == 0 && bytes[2] is 0 or 2 => false,
                198 when bytes[1] is 18 or 19 => false,
                198 when bytes[1] == 51 && bytes[2] == 100 => false,
                203 when bytes[1] == 0 && bytes[2] == 113 => false,
                >= 224 => false,
                _ => true
            };
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        if (address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal)
        {
            return false;
        }

        if ((bytes[0] & 0xfe) == 0xfc)
        {
            return false;
        }

        return !(bytes[0] == 0x20
            && bytes[1] == 0x01
            && bytes[2] == 0x0d
            && bytes[3] == 0xb8);
    }

    public static string StatusForHttpCode(int statusCode) => statusCode switch
    {
        >= 200 and < 400 => "verified",
        401 or 403 => "verified",
        >= 400 and < 500 => "failed",
        _ => "unavailable"
    };
}

public sealed class WebsiteProbe : IDisposable
{
    private const int MaximumRedirects = 3;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);
    private readonly HttpClient _client;

    public WebsiteProbe()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip
                | DecompressionMethods.Deflate
                | DecompressionMethods.Brotli,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = ConnectToPublicHostAsync
        };
        _client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public async Task<WebsiteProbeResult> CheckAsync(Uri initialUri, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        try
        {
            var currentUri = initialUri;
            for (var redirectCount = 0; redirectCount <= MaximumRedirects; redirectCount++)
            {
                var addresses = await ResolveAndValidateAsync(currentUri.Host, timeout.Token);
                using var response = await SendAsync(currentUri, timeout.Token);
                var statusCode = (int)response.StatusCode;

                if (statusCode is >= 300 and < 400 && response.Headers.Location is not null)
                {
                    if (redirectCount == MaximumRedirects)
                    {
                        return Failure(
                            initialUri,
                            currentUri,
                            "failed",
                            statusCode,
                            "too_many_redirects",
                            $"The website exceeded the limit of {MaximumRedirects} redirects.",
                            stopwatch,
                            redirectCount,
                            addresses.Length);
                    }

                    var redirectUri = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(currentUri, response.Headers.Location);
                    if (!WebsitePresencePolicy.TryNormalizeWebsiteUrl(
                            redirectUri.ToString(),
                            out var normalizedRedirect,
                            out var redirectErrorCode,
                            out var redirectErrorMessage))
                    {
                        return Failure(
                            initialUri,
                            currentUri,
                            "failed",
                            statusCode,
                            redirectErrorCode!,
                            redirectErrorMessage!,
                            stopwatch,
                            redirectCount,
                            addresses.Length);
                    }

                    currentUri = normalizedRedirect!;
                    continue;
                }

                var status = WebsitePresencePolicy.StatusForHttpCode(statusCode);
                var errorCode = status == "verified" ? null : "http_error";
                var errorMessage = status == "verified"
                    ? null
                    : $"The website responded with HTTP status {statusCode}.";
                var contentType = response.Content.Headers.ContentType?.MediaType;
                var strategy = "headers_only";
                int? bodyBytes = null;
                var bodyTruncated = false;
                var quality = WebsiteQualityAssessment.NotChecked;

                if (status == "verified"
                    && statusCode is >= 200 and < 300
                    && WebsiteQualityPolicy.IsHtmlMediaType(contentType))
                {
                    var body = await ReadLimitedHtmlAsync(response, timeout.Token);
                    bodyBytes = body.BytesRead;
                    bodyTruncated = body.Truncated;
                    strategy = "limited_html";
                    stopwatch.Stop();
                    quality = WebsiteQualityPolicy.Assess(
                        currentUri,
                        body.Html,
                        (int)stopwatch.ElapsedMilliseconds);
                }
                else
                {
                    stopwatch.Stop();
                }

                return new WebsiteProbeResult(
                    initialUri.ToString(),
                    currentUri.ToString(),
                    status,
                    statusCode,
                    errorCode,
                    errorMessage,
                    Evidence(
                        currentUri,
                        redirectCount,
                        addresses.Length,
                        strategy,
                        contentType,
                        bodyBytes,
                        bodyTruncated),
                    (int)stopwatch.ElapsedMilliseconds,
                    quality);
            }

            throw new InvalidOperationException("Unexpected redirect loop termination.");
        }
        catch (UnsafeWebsiteDestinationException exception)
        {
            return Failure(initialUri, null, "failed", null, "unsafe_destination", exception.Message, stopwatch);
        }
        catch (SocketException)
        {
            return Failure(
                initialUri,
                null,
                "unavailable",
                null,
                "dns_failure",
                "The website host could not be resolved by DNS.",
                stopwatch);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failure(
                initialUri,
                null,
                "unavailable",
                null,
                "timeout",
                $"The website did not respond within {RequestTimeout.TotalSeconds:0} seconds.",
                stopwatch);
        }
        catch (HttpRequestException exception)
        {
            var unsafeDestination = FindUnsafeDestination(exception);
            return unsafeDestination is not null
                ? Failure(initialUri, null, "failed", null, "unsafe_destination", unsafeDestination.Message, stopwatch)
                : Failure(
                    initialUri,
                    null,
                    "unavailable",
                    null,
                    "connection_failure",
                    "The website could not be reached over HTTP or HTTPS.",
                    stopwatch);
        }
    }

    public void Dispose() => _client.Dispose();

    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var get = CreateRequest(HttpMethod.Get, uri);
        return await _client.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private static async Task<LimitedHtmlBody> ReadLimitedHtmlAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream(WebsiteQualityPolicy.MaximumHtmlBytes);
        var chunk = new byte[8192];

        while (buffer.Length <= WebsiteQualityPolicy.MaximumHtmlBytes)
        {
            var remaining = WebsiteQualityPolicy.MaximumHtmlBytes + 1 - (int)buffer.Length;
            var read = await content.ReadAsync(
                chunk.AsMemory(0, Math.Min(chunk.Length, remaining)),
                cancellationToken);
            if (read == 0)
            {
                break;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        var bytes = buffer.ToArray();
        var truncated = bytes.Length > WebsiteQualityPolicy.MaximumHtmlBytes;
        var analyzedLength = Math.Min(bytes.Length, WebsiteQualityPolicy.MaximumHtmlBytes);
        var encoding = ResolveEncoding(response.Content.Headers.ContentType?.CharSet);
        return new LimitedHtmlBody(
            encoding.GetString(bytes, 0, analyzedLength),
            analyzedLength,
            truncated);
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            return Encoding.UTF8;
        }

        try
        {
            return Encoding.GetEncoding(charset.Trim('"', '\''));
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.UserAgent.ParseAdd("VitrineFlow-WebsiteCheck/2.0");
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.8,*/*;q=0.1");
        return request;
    }

    private static async ValueTask<Stream> ConnectToPublicHostAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var addresses = await ResolveAndValidateAsync(context.DnsEndPoint.Host, cancellationToken);
        Exception? lastException = null;

        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(
                    new IPEndPoint(address, context.DnsEndPoint.Port),
                    cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException)
            {
                lastException = exception;
                socket.Dispose();
            }
        }

        throw new HttpRequestException("No public address accepted the connection.", lastException);
    }

    private static async Task<IPAddress[]> ResolveAndValidateAsync(
        string host,
        CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
        if (addresses.Length == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        if (addresses.Any(address => !WebsitePresencePolicy.IsPublicAddress(address)))
        {
            throw new UnsafeWebsiteDestinationException(
                "The website resolves to a private, local or reserved network address and was blocked.");
        }

        return addresses;
    }

    private static WebsiteProbeResult Failure(
        Uri initialUri,
        Uri? finalUri,
        string status,
        int? httpStatusCode,
        string errorCode,
        string errorMessage,
        Stopwatch stopwatch,
        int redirects = 0,
        int resolvedAddresses = 0)
    {
        stopwatch.Stop();
        return new WebsiteProbeResult(
            initialUri.ToString(),
            finalUri?.ToString(),
            status,
            httpStatusCode,
            errorCode,
            errorMessage,
            Evidence(finalUri ?? initialUri, redirects, resolvedAddresses, "headers_only"),
            (int)stopwatch.ElapsedMilliseconds,
            WebsiteQualityAssessment.NotChecked);
    }

    private static IReadOnlyDictionary<string, object?> Evidence(
        Uri uri,
        int redirects,
        int resolvedAddresses,
        string strategy,
        string? contentType = null,
        int? bodyBytes = null,
        bool bodyTruncated = false) =>
        new Dictionary<string, object?>
        {
            ["host"] = uri.IdnHost,
            ["scheme"] = uri.Scheme,
            ["redirects"] = redirects,
            ["resolved_addresses"] = resolvedAddresses,
            ["strategy"] = strategy,
            ["content_type"] = contentType,
            ["body_bytes"] = bodyBytes,
            ["body_truncated"] = bodyTruncated
        };

    private static UnsafeWebsiteDestinationException? FindUnsafeDestination(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is UnsafeWebsiteDestinationException unsafeDestination)
            {
                return unsafeDestination;
            }
        }

        return null;
    }

    private sealed class UnsafeWebsiteDestinationException(string message) : Exception(message);
    private sealed record LimitedHtmlBody(string Html, int BytesRead, bool Truncated);
}

public static class WebsitePresenceRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<IResult> ListAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT
                b.id,
                b.display_name,
                latest_check.website_url,
                latest_check.final_url,
                COALESCE(latest_check.status, 'pending') AS status,
                COALESCE(latest_check.source, 'not_available') AS source,
                latest_check.http_status_code,
                latest_check.error_code,
                latest_check.error_message,
                COALESCE(latest_check.evidence, '{}'::jsonb)::text AS evidence,
                COALESCE(latest_check.mobile_status, 'not_checked') AS mobile_status,
                COALESCE(latest_check.quality_status, 'not_checked') AS quality_status,
                latest_check.quality_score,
                COALESCE(latest_check.quality_checks, '[]'::jsonb)::text AS quality_checks,
                latest_check.duration_ms,
                CASE
                    WHEN latest_check.status = 'pending' THEN NULL
                    ELSE latest_check.checked_at
                END AS checked_at
            FROM businesses b
            LEFT JOIN LATERAL (
                SELECT *
                FROM website_checks wc
                WHERE wc.business_id = b.id
                ORDER BY wc.checked_at DESC, wc.id DESC
                LIMIT 1
            ) latest_check ON true
            WHERE b.status <> 'blocked'
              AND NOT EXISTS (
                SELECT 1 FROM blocklist_entries block
                WHERE block.business_id = b.id
              )
              AND NOT COALESCE((
                SELECT event.status IN ('refused', 'removed')
                FROM commercial_pipeline_events event
                WHERE event.business_id = b.id
                ORDER BY event.occurred_at DESC, event.sequence_number DESC
                LIMIT 1
              ), false)
            ORDER BY b.created_at DESC;
            """,
            connection);

        var results = new List<WebsitePresenceResponse>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(Read(reader));
        }

        return Results.Ok(results);
    }

    public static async Task<IResult> CheckAsync(
        IConfiguration configuration,
        WebsiteProbe probe,
        Guid businessId,
        CheckWebsiteRequest request,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            null,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        if (await CommercialOperationsRepository.IsCommerciallyClosedAsync(
            connection,
            null,
            businessId,
            cancellationToken))
        {
            return CommercialOperationsRepository.CommerciallyClosedResult(businessId);
        }

        var businessName = await FindBusinessNameAsync(connection, businessId, cancellationToken);
        if (businessName is null)
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No business was found for the provided id.",
                new[] { $"Business id: {businessId}" }));
        }

        var importedUrl = await FindLatestWebsiteUrlAsync(connection, businessId, cancellationToken);
        var rawUrl = string.IsNullOrWhiteSpace(request.WebsiteUrl) ? importedUrl : request.WebsiteUrl;
        var source = string.IsNullOrWhiteSpace(request.WebsiteUrl)
            ? importedUrl is null ? "not_available" : "imported"
            : "provided";

        WebsiteProbeResult result;
        if (!WebsitePresencePolicy.TryNormalizeWebsiteUrl(
                rawUrl,
                out var websiteUri,
                out var errorCode,
                out var errorMessage))
        {
            result = new WebsiteProbeResult(
                rawUrl?.Trim() ?? string.Empty,
                null,
                errorCode == "website_not_provided" ? "unavailable" : "failed",
                null,
                errorCode,
                errorMessage,
                new Dictionary<string, object?> { ["strategy"] = "validation_only" },
                0,
                WebsiteQualityAssessment.NotChecked);
        }
        else
        {
            result = await probe.CheckAsync(websiteUri!, cancellationToken);
        }

        var checkedAt = DateTime.UtcNow;
        var response = new WebsitePresenceResponse(
            businessId,
            businessName,
            string.IsNullOrWhiteSpace(result.WebsiteUrl) ? rawUrl?.Trim() : result.WebsiteUrl,
            result.FinalUrl,
            result.Status,
            source,
            result.HttpStatusCode,
            result.ErrorCode,
            result.ErrorMessage,
            result.Evidence,
            result.Quality.MobileStatus,
            result.Quality.Status,
            result.Quality.Score,
            result.Quality.Checks,
            result.DurationMs,
            checkedAt);

        await StoreAsync(connection, response, cancellationToken);
        return Results.Ok(response);
    }

    private static async Task<string?> FindBusinessNameAsync(
        NpgsqlConnection connection,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT display_name FROM businesses WHERE id = @id;",
            connection);
        command.Parameters.AddWithValue("id", businessId);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    private static async Task<string?> FindLatestWebsiteUrlAsync(
        NpgsqlConnection connection,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT website_url
            FROM website_checks
            WHERE business_id = @businessId
              AND website_url IS NOT NULL
              AND length(trim(website_url)) > 0
            ORDER BY checked_at DESC, id DESC
            LIMIT 1;
            """,
            connection);
        command.Parameters.AddWithValue("businessId", businessId);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    private static async Task StoreAsync(
        NpgsqlConnection connection,
        WebsitePresenceResponse response,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO website_checks (
                id, business_id, checked_at, website_url, status, mobile_status, notes,
                source, final_url, http_status_code, error_code, error_message,
                evidence, quality_status, quality_score, quality_checks, duration_ms
            )
            VALUES (
                @id, @businessId, @checkedAt, @websiteUrl, @status, @mobileStatus, @notes,
                @source, @finalUrl, @httpStatusCode, @errorCode, @errorMessage,
                @evidence::jsonb, @qualityStatus, @qualityScore, @qualityChecks::jsonb, @durationMs
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", response.BusinessId);
            command.Parameters.AddWithValue("checkedAt", response.CheckedAt!.Value);
            command.Parameters.AddWithValue("websiteUrl", DbValue(response.WebsiteUrl));
            command.Parameters.AddWithValue("status", response.Status);
            command.Parameters.AddWithValue("notes", DbValue(response.ErrorMessage));
            command.Parameters.AddWithValue("source", response.Source);
            command.Parameters.AddWithValue("finalUrl", DbValue(response.FinalUrl));
            command.Parameters.AddWithValue("httpStatusCode", DbValue(response.HttpStatusCode));
            command.Parameters.AddWithValue("errorCode", DbValue(response.ErrorCode));
            command.Parameters.AddWithValue("errorMessage", DbValue(response.ErrorMessage));
            command.Parameters.AddWithValue("evidence", JsonSerializer.Serialize(response.Evidence, JsonOptions));
            command.Parameters.AddWithValue("mobileStatus", response.MobileStatus);
            command.Parameters.AddWithValue("qualityStatus", response.QualityStatus);
            command.Parameters.AddWithValue("qualityScore", DbValue(response.QualityScore));
            command.Parameters.AddWithValue(
                "qualityChecks",
                JsonSerializer.Serialize(response.QualityChecks, JsonOptions));
            command.Parameters.AddWithValue("durationMs", DbValue(response.DurationMs));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                'website_presence_checked',
                'local-api',
                jsonb_build_object(
                    'status', @status,
                    'source', @source,
                    'website_url', @websiteUrl::text,
                    'http_status_code', @httpStatusCode::integer,
                    'error_code', @errorCode::text,
                    'quality_status', @qualityStatus,
                    'quality_score', @qualityScore::integer
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", response.BusinessId);
            command.Parameters.AddWithValue("status", response.Status);
            command.Parameters.AddWithValue("source", response.Source);
            command.Parameters.AddWithValue("websiteUrl", DbValue(response.WebsiteUrl));
            command.Parameters.AddWithValue("httpStatusCode", DbValue(response.HttpStatusCode));
            command.Parameters.AddWithValue("errorCode", DbValue(response.ErrorCode));
            command.Parameters.AddWithValue("qualityStatus", response.QualityStatus);
            command.Parameters.AddWithValue("qualityScore", DbValue(response.QualityScore));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static WebsitePresenceResponse Read(NpgsqlDataReader reader)
    {
        var evidence = JsonSerializer.Deserialize<Dictionary<string, object?>>(
                reader.GetString(reader.GetOrdinal("evidence")),
                JsonOptions)
            ?? new Dictionary<string, object?>();
        var qualityChecks = JsonSerializer.Deserialize<List<WebsiteQualityCheck>>(
                reader.GetString(reader.GetOrdinal("quality_checks")),
                JsonOptions)
            ?? new List<WebsiteQualityCheck>();

        return new WebsitePresenceResponse(
            reader.GetGuid(reader.GetOrdinal("id")),
            reader.GetString(reader.GetOrdinal("display_name")),
            NullableString(reader, "website_url"),
            NullableString(reader, "final_url"),
            reader.GetString(reader.GetOrdinal("status")),
            reader.GetString(reader.GetOrdinal("source")),
            NullableInt(reader, "http_status_code"),
            NullableString(reader, "error_code"),
            NullableString(reader, "error_message"),
            evidence,
            reader.GetString(reader.GetOrdinal("mobile_status")),
            reader.GetString(reader.GetOrdinal("quality_status")),
            NullableInt(reader, "quality_score"),
            qualityChecks,
            NullableInt(reader, "duration_ms"),
            NullableDateTime(reader, "checked_at"));
    }

    private static string? NullableString(NpgsqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static int? NullableInt(NpgsqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }

    private static DateTime? NullableDateTime(NpgsqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetDateTime(ordinal);
    }

    private static object DbValue(object? value) => value ?? DBNull.Value;
}
