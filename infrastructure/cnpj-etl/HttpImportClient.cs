using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;

namespace VitrineFlow.CnpjEtl;

public interface IRecordImporter
{
    Task ImportAsync(CnpjImportPayload payload, CancellationToken cancellationToken);
}

public sealed record ImportClientSettings(
    Uri Endpoint,
    string AutomationKey,
    double RequestsPerSecond,
    int MaxAttempts,
    TimeSpan RequestTimeout,
    TimeSpan InitialBackoff,
    TimeSpan MaximumBackoff);

public sealed class HttpImportClient : IRecordImporter, IDisposable
{
    public const string AutomationKeyHeader = "X-VitrineFlow-Automation-Key";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;
    private readonly ImportClientSettings _settings;
    private readonly RequestRateGate _rateGate;
    public HttpImportClient(ImportClientSettings settings, HttpMessageHandler? handler = null)
    {
        if (string.IsNullOrWhiteSpace(settings.AutomationKey)
            || settings.AutomationKey.Length < 16
            || settings.AutomationKey.Any(char.IsControl))
        {
            throw new SafeEtlException("A variável de ambiente da chave de automação está inválida.");
        }

        _settings = settings;
        _httpClient = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
            : new HttpClient(handler, disposeHandler: false);
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("VitrineFlow-CnpjEtl/1.0");
        _rateGate = new RequestRateGate(settings.RequestsPerSecond);
    }

    public async Task ImportAsync(CnpjImportPayload payload, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= _settings.MaxAttempts; attempt++)
        {
            await _rateGate.WaitAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post, _settings.Endpoint)
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            };
            request.Headers.TryAddWithoutValidation(AutomationKeyHeader, _settings.AutomationKey);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_settings.RequestTimeout);
            try
            {
                using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                if (!IsTransient(response.StatusCode) || attempt == _settings.MaxAttempts)
                {
                    throw PermanentFailure(response.StatusCode, transientExhausted: IsTransient(response.StatusCode));
                }

                var delay = ComputeDelay(attempt, response.Headers.RetryAfter);
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt == _settings.MaxAttempts)
                {
                    throw new SafeEtlException(
                        "A API não respondeu dentro do limite após todas as tentativas.",
                        exception);
                }

                await Task.Delay(ComputeDelay(attempt, null), cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                if (attempt == _settings.MaxAttempts)
                {
                    throw new SafeEtlException(
                        "A API permaneceu indisponível após todas as tentativas.",
                        exception);
                }

                await Task.Delay(ComputeDelay(attempt, null), cancellationToken);
            }
        }

        throw new UnreachableException();
    }

    public void Dispose() => _httpClient.Dispose();

    private TimeSpan ComputeDelay(int attempt, RetryConditionHeaderValue? retryAfter)
    {
        TimeSpan delay;
        if (retryAfter?.Delta is { } delta)
        {
            delay = delta;
        }
        else if (retryAfter?.Date is { } date)
        {
            delay = date - DateTimeOffset.UtcNow;
        }
        else
        {
            var multiplier = Math.Pow(2, attempt - 1);
            var jitter = 1 + (Random.Shared.NextDouble() * 0.25);
            delay = TimeSpan.FromMilliseconds(_settings.InitialBackoff.TotalMilliseconds * multiplier * jitter);
        }

        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        return delay > _settings.MaximumBackoff ? _settings.MaximumBackoff : delay;
    }

    private static bool IsTransient(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    private static SafeEtlException PermanentFailure(HttpStatusCode statusCode, bool transientExhausted)
    {
        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new SafeEtlException("A API recusou a autenticação da automação.");
        }

        return transientExhausted
            ? new SafeEtlException(
                $"A API continuou indisponível após o limite de tentativas (HTTP {(int)statusCode}).")
            : new SafeEtlException(
                $"A API rejeitou um registro (HTTP {(int)statusCode}); a execução foi interrompida.");
    }
}

internal sealed class RequestRateGate
{
    private readonly double _minimumIntervalTicks;
    private long _lastRequestTimestamp;

    public RequestRateGate(double requestsPerSecond)
    {
        if (!double.IsFinite(requestsPerSecond) || requestsPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requestsPerSecond));
        }

        _minimumIntervalTicks = Stopwatch.Frequency / requestsPerSecond;
    }

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        var last = Interlocked.Read(ref _lastRequestTimestamp);
        if (last != 0)
        {
            var elapsed = Stopwatch.GetTimestamp() - last;
            var remainingTicks = _minimumIntervalTicks - elapsed;
            if (remainingTicks > 0)
            {
                var delay = TimeSpan.FromSeconds(remainingTicks / Stopwatch.Frequency);
                await Task.Delay(delay, cancellationToken);
            }
        }

        Interlocked.Exchange(ref _lastRequestTimestamp, Stopwatch.GetTimestamp());
    }
}
