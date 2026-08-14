using System.Text;

namespace VitrineFlow.CnpjEtl;

public static class CnpjEtlApplication
{
    public static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (CommandLineOptions.IsHelpRequested(args))
        {
            Console.WriteLine(CommandLineOptions.HelpText);
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var options = CommandLineOptions.Parse(args, today);
            using var importer = CreateImporter(options);
            var runner = new CnpjEtlRunner(new ConsoleEtlLog());
            await runner.RunAsync(options, importer, today, cancellation.Token);
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Execução cancelada; o checkpoint preserva os registros já concluídos.");
            return 130;
        }
        catch (SafeEtlException exception)
        {
            Console.Error.WriteLine($"Erro: {exception.Message}");
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                $"Erro inesperado ({exception.GetType().Name}); nenhum conteúdo de registro foi exibido.");
            return 3;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static HttpImportClient? CreateImporter(EtlOptions options)
    {
        if (options.DryRun)
        {
            return null;
        }

        var key = Environment.GetEnvironmentVariable(options.CnpjImportKeyEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new SafeEtlException(
                "A variável de ambiente configurada para a chave dedicada de importação CNPJ não está definida.");
        }

        return new HttpImportClient(new ImportClientSettings(
            options.Endpoint!,
            key,
            options.RequestsPerSecond,
            options.MaxAttempts,
            options.RequestTimeout,
            options.InitialBackoff,
            options.MaximumBackoff));
    }
}
