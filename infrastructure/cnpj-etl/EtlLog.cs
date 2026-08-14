namespace VitrineFlow.CnpjEtl;

public interface IEtlLog
{
    void Information(string message);

    void Progress(string stage, long rowsRead, long selected);

    void Summary(EtlCounters counters, bool dryRun);
}

public sealed class ConsoleEtlLog : IEtlLog
{
    public void Information(string message) =>
        Console.WriteLine($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {message}");

    public void Progress(string stage, long rowsRead, long selected) =>
        Information($"{stage}: linhas={rowsRead:N0}, selecionados={selected:N0}.");

    public void Summary(EtlCounters counters, bool dryRun)
    {
        Information(
            $"Resumo: estabelecimentos={counters.EstablishmentRowsRead:N0}, "
            + $"ativos={counters.ActiveRows:N0}, filtrados={counters.FilteredRows:N0}, "
            + $"inválidos={counters.InvalidRows:N0}, já concluídos={counters.AlreadyCompleted:N0}, "
            + $"selecionados={counters.CandidatesSelected:N0}, "
            + (dryRun
                ? $"dry-run={counters.DryRunRecords:N0}."
                : $"importados={counters.Imported:N0}."));
    }
}

public sealed class NullEtlLog : IEtlLog
{
    public void Information(string message)
    {
    }

    public void Progress(string stage, long rowsRead, long selected)
    {
    }

    public void Summary(EtlCounters counters, bool dryRun)
    {
    }
}
