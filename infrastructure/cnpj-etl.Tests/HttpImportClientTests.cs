using System.Net;
using System.Text.Json;
using VitrineFlow.CnpjEtl;
using Xunit;

namespace VitrineFlow.CnpjEtl.Tests;

public sealed class HttpImportClientTests
{
    [Fact]
    public async Task RetriesTransientResponseAndSendsKeyOnlyInHeader()
    {
        var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable, HttpStatusCode.Created);
        var secret = new string('k', 32);
        using var client = new HttpImportClient(Settings(secret), handler);

        await client.ImportAsync(Payload(), CancellationToken.None);

        Assert.Equal(2, handler.Calls);
        Assert.All(handler.Keys, key => Assert.Equal(secret, key));
        Assert.All(handler.Bodies, body =>
        {
            Assert.Contains("\"cnpj\":\"12ABC34501DE35\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, body, StringComparison.Ordinal);
            Assert.DoesNotContain("socio", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("email", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("phone", body, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task PermanentFailureDoesNotExposeKeyOrRecord()
    {
        var handler = new SequenceHandler(HttpStatusCode.BadRequest);
        var secret = new string('k', 32);
        using var client = new HttpImportClient(Settings(secret), handler);

        var exception = await Assert.ThrowsAsync<SafeEtlException>(() =>
            client.ImportAsync(Payload(), CancellationToken.None));

        Assert.DoesNotContain(secret, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Payload().Cnpj, exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("curta")]
    [InlineData("segredo-valido-com\nquebra")]
    public void UnsafeAutomationKeyIsRejectedBeforeAnyRequest(string key)
    {
        Assert.Throws<SafeEtlException>(() => new HttpImportClient(Settings(key)));
    }

    private static ImportClientSettings Settings(string key) => new(
        new Uri("https://api.example.test/sources/cnpj/import"),
        key,
        100_000,
        3,
        TimeSpan.FromSeconds(2),
        TimeSpan.Zero,
        TimeSpan.Zero);

    private static CnpjImportPayload Payload() => new(
        "12ABC34501DE35",
        "EMPRESA SINTÉTICA LTDA",
        "Empresa sintética",
        "4321500",
        "Instalação e manutenção elétrica",
        "MANAUS",
        "AM",
        "02",
        new DateOnly(2026, 7, 1),
        "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/");

    private sealed class SequenceHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _statuses = new(statuses);

        public int Calls { get; private set; }

        public List<string?> Keys { get; } = new();

        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            Keys.Add(request.Headers.TryGetValues(HttpImportClient.AutomationKeyHeader, out var values)
                ? values.Single()
                : null);
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(_statuses.Dequeue());
        }
    }
}
