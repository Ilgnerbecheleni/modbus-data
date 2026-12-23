using System.Text;
using MiniScada.Application.Contracts;
using MiniScada.Application.History;
using MiniScada.Application.Persistence;
using MiniScada.Domain.Common;
using MiniScada.Domain.History;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Services;

/// <summary>Consulta e exportação do que o historiador gravou. Só lê o banco.</summary>
public sealed class HistoryService(HistorianService historian, Func<ScadaProject> project, EventLog log)
{
    private const string Source = "Histórico";
    private const int Buckets = 500;
    private const int MaxListed = 500;

    private CancellationTokenSource? _current;

    public Task<IReadOnlyList<HistorySeries>> QueryAsync(HistoryQuery query, CancellationToken cancellationToken) =>
        ReadAsync(query, async (repository, tags, token) =>
        {
            var breakOnSilence = project().Historian.Mode is RecordingMode.Interval;
            var series = new List<HistorySeries>(tags.Count);
            foreach (var tag in tags)
            {
                var reducer = new SeriesReducer(query.From, query.To, Buckets, breakOnSilence);
                await foreach (var entry in repository.StreamHistoryAsync([tag.Name], query.From, query.To, token)) reducer.Add(entry);
                series.Add(reducer.ToSeries(tag.Id));
            }
            return (IReadOnlyList<HistorySeries>)series;
        }, cancellationToken);

    /// <summary>As leituras mais recentes do período, uma a uma, para a tabela.</summary>
    public Task<IReadOnlyList<HistoryReading>> ListAsync(HistoryQuery query, CancellationToken cancellationToken) =>
        ReadAsync(query, async (repository, tags, token) =>
        {
            var found = new List<HistoryReading>();
            foreach (var tag in tags)
            {
                var entries = await repository.GetHistoryAsync(tag.Name, query.From, query.To, MaxListed, token);
                found.AddRange(entries.Select(e => new HistoryReading(tag.Id, e.Timestamp, e.ScaledValue, e.Quality)));
            }
            return (IReadOnlyList<HistoryReading>)[.. found.OrderByDescending(r => r.Timestamp).Take(MaxListed)];
        }, cancellationToken);

    public async Task<ExportedFile> ExportAsync(HistoryExport request, IFilePicker files, CancellationToken cancellationToken)
    {
        var tags = Validate(request.TagIds, request.From, request.To);
        var repository = Repository();
        // Primeiro passo de propósito: a janela de escolha precisa abrir na thread da interface.
        if (await files.PickCsvFileAsync($"historico_{DateTime.Now:yyyy-MM-dd_HHmm}.csv") is not { } path) return new(null, 0);

        // Escreve ao lado e só troca no fim: uma falha no meio não deixa um arquivo pela metade nem estraga o anterior.
        var partial = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var rows = await Task.Run(async () =>
            {
                // O UTF-8 com BOM faz o Excel reconhecer os acentos.
                await using var output = new StreamWriter(partial, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                return await new HistoryCsv(output, tags, request.Format, TimeZoneInfo.Local).WriteAsync(
                    repository.StreamHistoryAsync([.. tags.Select(t => t.Name)], request.From, request.To, cancellationToken), request.Layout, cancellationToken);
            }, cancellationToken);

            if (rows == 0) throw Failure(BridgeErrorCode.NotFound, "Não há leituras gravadas dessas tags no período.");
            File.Move(partial, path, overwrite: true);
            log.Info(Source, $"{rows} linhas exportadas para {path}.");
            return new(path, rows);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Failure(BridgeErrorCode.Internal, $"Não foi possível salvar o arquivo. Se ele estiver aberto no Excel, feche e tente de novo. {ex.Message}");
        }
        catch (Exception ex) when (ex is not (ScadaException or OperationCanceledException))
        {
            throw Failure(BridgeErrorCode.Internal, $"Não foi possível ler o histórico: {ex.Message}");
        }
        finally
        {
            try { File.Delete(partial); } // não faz nada se o arquivo já foi movido
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Error(Source, $"O arquivo temporário {partial} não foi apagado: {ex.Message}"); }
        }
    }

    /// <summary>Uma consulta nova cancela a anterior: a tela só mostra a última, e um período longo ocuparia o banco à toa.</summary>
    private async Task<T> ReadAsync<T>(
        HistoryQuery query, Func<IDataRepository, IReadOnlyList<TagConfig>, CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        var tags = Validate(query.TagIds, query.From, query.To);
        var repository = Repository();

        using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (Interlocked.Exchange(ref _current, source) is { } previous)
        {
            try { await previous.CancelAsync(); }
            catch (ObjectDisposedException) { /* terminou neste instante */ }
        }
        try
        {
            // Task.Run porque o SQLite trabalha de forma síncrona.
            return await Task.Run(() => read(repository, tags, source.Token), source.Token);
        }
        catch (Exception) when (source.IsCancellationRequested)
        {
            throw Failure(BridgeErrorCode.Internal, "A consulta foi substituída por outra mais nova.");
        }
        catch (Exception ex)
        {
            throw Failure(BridgeErrorCode.Internal, $"Não foi possível ler o histórico: {ex.Message}");
        }
        finally
        {
            Interlocked.CompareExchange(ref _current, null, source);
        }
    }

    private IDataRepository Repository() =>
        historian.ReadyRepository ?? throw Failure(BridgeErrorCode.Internal, "O banco do histórico não está disponível. Confira a página Conexão.");

    private IReadOnlyList<TagConfig> Validate(IReadOnlyList<Guid> tagIds, DateTimeOffset from, DateTimeOffset to)
    {
        // A ordem do cadastro vale para as colunas do CSV; tag excluída enquanto a tela estava aberta é ignorada.
        var tags = project().Tags.Where(t => tagIds.Contains(t.Id)).ToList();
        var errors = new List<ValidationError>();
        if (tags.Count == 0) errors.Add(new(nameof(HistoryQuery.TagIds), "Escolha ao menos uma tag."));
        if (from >= to) errors.Add(new(nameof(HistoryQuery.From), "O início do período deve ser antes do fim."));
        ScadaException.ThrowIfInvalid(errors);
        return tags;
    }

    private static ScadaException Failure(BridgeErrorCode code, string message) => new(new(code, message));
}
