using ECommerceDatabase.Consoles;
using ECommerceDatabase.Flags;
using ECommerceDatabase.Indexes;
using ECommerceDatabase.TableReaders;
using ECommerceDatabase.TableReaders.Models;
using System.Diagnostics;
using System.Text;

namespace ECommerceDatabase.Benchmarks;

// Roda os experimentos pedidos no  sobre uma tabela e gera um relatório em Markdown:
//   3.1 tempo de criação de cada índice (parcial em arquivo e hash em memória);
//   3.2 consultas pela chave (busca binária direta x índice parcial) e por uma coluna não-chave
//       (busca exaustiva no arquivo x índice hash);
//   3.3 inclusão e remoção de registros: modificar o índice hash incrementalmente x recriá-lo.
// As inclusões/remoções são feitas numa CÓPIA temporária do arquivo, então os dados originais não são alterados.
public sealed class IndexBenchmark<TRecord, TKey>
    where TRecord : class, ITableRecord<TKey>
    where TKey : IComparable<TKey>
{
    private const int QueryCount = 5;           // quantidade de consultas (o enunciado pede 4 ou 5)
    private const int ModificationCount = 100;  // registros incluídos e removidos no experimento 3.3
    private const int FastRepeats = 20;         // consultas rápidas são repetidas e o tempo é a média
    private const int RandomSeed = 42;          // semente fixa: as mesmas consultas a cada execução

    private readonly string _tableName;
    private readonly string _fileSlug;
    private readonly string _dataFilePath;
    private readonly TableReader<TRecord, TKey> _reader;
    private readonly Func<string, TableReader<TRecord, TKey>> _openReader;
    private readonly Func<TableReader<TRecord, TKey>, IReadOnlyList<IColumnHashIndex<TRecord>>> _createColumnIndexes;
    private readonly Func<TableReader<TRecord, TKey>, TRecord, TRecord> _createNewRecord;

    // createNewRecord recebe o leitor e um registro existente (modelo) e devolve um registro NOVO, com chave inédita,
    // reaproveitando os demais valores do modelo (assim a coluna indexada recebe valores que existem de verdade).
    public IndexBenchmark(
        string tableName,
        string fileSlug,
        string dataFilePath,
        TableReader<TRecord, TKey> reader,
        Func<string, TableReader<TRecord, TKey>> openReader,
        Func<TableReader<TRecord, TKey>, IReadOnlyList<IColumnHashIndex<TRecord>>> createColumnIndexes,
        Func<TableReader<TRecord, TKey>, TRecord, TRecord> createNewRecord)
    {
        _tableName = tableName;
        _fileSlug = fileSlug;
        _dataFilePath = dataFilePath;
        _reader = reader;
        _openReader = openReader;
        _createColumnIndexes = createColumnIndexes;
        _createNewRecord = createNewRecord;
    }

    public void RunInteractive()
    {
        var columns = _createColumnIndexes(_reader);

        var columnPosition = ConsolePrompts.AskColumn(
            "Escolha a coluna (que não seja a chave de ordenação) para o índice hash do experimento:",
            columns,
            showBuiltStatus: false);

        if (columnPosition == null)
            return;

        var message =
            "O experimento lê o arquivo de dados várias vezes e recria o índice parcial (.idx). " +
            "Inclusões e remoções são testadas numa cópia temporária do arquivo, sem alterar os dados originais. " +
            "Pode demorar em arquivos grandes. Continuar?";

        if (!ConsoleUtils.Confirm(message))
            return;

        Console.Clear();
        Console.WriteLine();

        string report;
        try
        {
            report = Run(columnPosition.Value, line => Console.WriteLine(line));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine("O experimento falhou: {0}", exception.Message);
            Console.WriteLine();
            Console.WriteLine("Pressione qualquer tecla para continuar.");
            ConsoleUtils.WaitForAnyKey();
            return;
        }

        Console.Clear();
        Console.WriteLine(report);

        var directory = Path.GetDirectoryName(Path.GetFullPath(_dataFilePath)) ?? ".";
        var reportPath = Path.Combine(directory, $"resultados_{_fileSlug}_{DateTime.Now:yyyyMMdd_HHmmss}.md");
        File.WriteAllText(reportPath, report, Encoding.UTF8);

        Console.WriteLine("Relatório salvo em: {0}", reportPath);
        Console.WriteLine();
        Console.WriteLine("Pressione qualquer tecla para continuar.");
        ConsoleUtils.WaitForAnyKey();
    }

    private string Run(int columnPosition, Action<string> log)
    {
        var random = new Random(RandomSeed);
        var hashIndex = _createColumnIndexes(_reader)[columnPosition];
        var report = new StringBuilder();

        report.AppendLine($"# Experimentos de índices — {_tableName}");
        report.AppendLine();
        report.AppendLine($"- Data: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
        report.AppendLine($"- Arquivo de dados: `{_dataFilePath}`");
        report.AppendLine($"- Registros no arquivo (inclusive removidos): {_reader.PhysicalRecordsCount:N0}");
        report.AppendLine($"- Coluna do índice hash: **{hashIndex.ColumnName}**");
        report.AppendLine("- Resolução de colisões do índice hash: encadeamento separado (lista encadeada por bucket); a tabela dobra de tamanho quando o fator de carga passa de 0,75.");
        report.AppendLine();

        if (_reader.PhysicalRecordsCount == 0)
        {
            report.AppendLine("A tabela está vazia. Importe os dados iniciais antes de rodar os experimentos.");
            return report.ToString();
        }

        // ---------- 3.1 Criação dos índices ----------
        log("Criando o índice parcial (arquivo)...");
        var start = Stopwatch.GetTimestamp();
        var partialEntries = _reader.RebuildPartialIndex();
        var partialCreationMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        log("Criando o índice hash (memória)...");
        var hashCreationMs = hashIndex.Build().TotalMilliseconds;
        var stats = hashIndex.GetStats();

        report.AppendLine("## 1. Tempo de criação dos índices");
        report.AppendLine();
        AppendTable(report,
            ["Índice", "Onde fica", "Coluna", "Tempo de criação", "Conteúdo"],
            [
                ["Parcial", "arquivo .idx (+ memória)", "chave de ordenação", FormatMs(partialCreationMs), $"{partialEntries:N0} entradas"],
                ["Hash", "memória", hashIndex.ColumnName, FormatMs(hashCreationMs), $"{stats.KeyCount:N0} valores distintos / {stats.RecordCount:N0} registros"]
            ]);
        report.AppendLine($"Estatísticas da tabela hash: {stats}.");
        report.AppendLine();

        // ---------- 3.2a Consultas pela chave de ordenação ----------
        log("Consultas pela chave de ordenação...");
        var keySamples = SampleRecords(_reader, random, QueryCount, r => r.Key);

        var keyRows = new List<string[]>();
        double directTotal = 0, partialTotal = 0;
        for (var i = 0; i < keySamples.Count; i++)
        {
            var key = keySamples[i].Key;

            var directMs = MeasureMs(FastRepeats, warmUp: true, () => _reader.TryGetRecord(key));
            var partialMs = MeasureMs(FastRepeats, warmUp: true, () => _reader.TryGetRecordByIndex(key));

            var direct = _reader.TryGetRecord(key);
            var byPartial = _reader.TryGetRecordByIndex(key);
            var same = direct != null && byPartial != null && direct.Key.CompareTo(byPartial.Key) == 0;

            directTotal += directMs;
            partialTotal += partialMs;
            keyRows.Add([(i + 1).ToString(), key.ToString() ?? string.Empty, FormatMs(directMs), FormatMs(partialMs), same ? "sim" : "NÃO"]);
        }

        if (keySamples.Count > 0)
            keyRows.Add(["", "**média**", FormatMs(directTotal / keySamples.Count), FormatMs(partialTotal / keySamples.Count), ""]);

        report.AppendLine("## 2. Consultas pela chave de ordenação");
        report.AppendLine();
        report.AppendLine($"Cada tempo é a média de {FastRepeats} execuções da mesma consulta (após uma execução de aquecimento).");
        report.AppendLine();
        AppendTable(report, ["#", "Chave", "Busca binária direta no arquivo", "Índice parcial", "Mesmo resultado"], keyRows);

        // ---------- 3.2b Consultas por coluna não-chave ----------
        log("Consultas pela coluna do índice hash...");
        var columnSamples = SampleRecords(_reader, random, QueryCount, hashIndex.GetValue);

        var columnRows = new List<string[]>();
        double exhaustiveTotal = 0, hashTotal = 0;
        for (var i = 0; i < columnSamples.Count; i++)
        {
            var value = hashIndex.GetValue(columnSamples[i]);

            List<TRecord> exhaustive = [];
            List<TRecord> byHash = [];

            // A busca exaustiva lê o arquivo inteiro: é medida uma vez só (o índice hash já leu o arquivo ao ser criado,
            // então o cache do sistema operacional está em condições parecidas para todas as consultas).
            var exhaustiveMs = MeasureMs(1, warmUp: false, () => exhaustive = hashIndex.SearchExhaustive(value));
            var hashMs = MeasureMs(FastRepeats, warmUp: true, () => byHash = hashIndex.SearchByHash(value));

            var speedup = hashMs > 0 ? exhaustiveMs / hashMs : double.PositiveInfinity;
            var consistent = exhaustive.Count == byHash.Count ? "" : " (**contagens diferentes!**)";

            exhaustiveTotal += exhaustiveMs;
            hashTotal += hashMs;
            columnRows.Add([
                (i + 1).ToString(),
                value.ToString() ?? string.Empty,
                $"{byHash.Count:N0}{consistent}",
                FormatMs(exhaustiveMs),
                FormatMs(hashMs),
                $"{speedup:N0}x"]);
        }

        if (columnSamples.Count > 0)
        {
            var averageSpeedup = hashTotal > 0 ? exhaustiveTotal / hashTotal : double.PositiveInfinity;
            columnRows.Add(["", "**média**", "", FormatMs(exhaustiveTotal / columnSamples.Count), FormatMs(hashTotal / columnSamples.Count), $"{averageSpeedup:N0}x"]);
        }

        report.AppendLine($"## 3. Consultas pela coluna \"{hashIndex.ColumnName}\" (não é chave de ordenação)");
        report.AppendLine();
        report.AppendLine($"Busca exaustiva: uma execução. Índice hash: média de {FastRepeats} execuções (inclui ler os registros encontrados no arquivo).");
        report.AppendLine();
        AppendTable(report, ["#", "Valor", "Registros encontrados", "Busca exaustiva no arquivo", "Índice hash", "Ganho"], columnRows);

        // ---------- 3.3 Inclusão e remoção ----------
        AppendModificationExperiment(report, columnPosition, random, log);

        return report.ToString();
    }

    private void AppendModificationExperiment(StringBuilder report, int columnPosition, Random random, Action<string> log)
    {
        report.AppendLine("## 4. Inclusão e remoção de registros (modificar x recriar o índice hash)");
        report.AppendLine();

        var tempPath = Path.Combine(Path.GetTempPath(), $"index-benchmark-{Guid.NewGuid():N}.bin");

        try
        {
            log("Copiando o arquivo de dados para um arquivo temporário...");
            CopyFile(_dataFilePath, tempPath);

            using var copyReader = _openReader(tempPath);
            var copyIndex = _createColumnIndexes(copyReader)[columnPosition];
            copyIndex.Build();

            // ----- Inclusões -----
            log("Incluindo registros...");
            var templates = SampleRecords(copyReader, random, ModificationCount, r => r.Key);

            double insertFileMs = 0, insertIndexMs = 0;
            foreach (var template in templates)
            {
                var newRecord = _createNewRecord(copyReader, template);

                var t0 = Stopwatch.GetTimestamp();
                var result = copyReader.Insert(newRecord);
                var t1 = Stopwatch.GetTimestamp();
                copyIndex.NotifyInserted(newRecord, result);
                var t2 = Stopwatch.GetTimestamp();

                insertFileMs += Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds;
                insertIndexMs += Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds;
            }

            var statsAfterInsertModify = copyIndex.GetStats();
            var insertQueryOk = QueryMatchesExhaustive(copyIndex, templates);

            log("Recriando o índice hash após as inclusões...");
            var insertRebuildMs = copyIndex.Build().TotalMilliseconds;
            var statsAfterInsertRebuild = copyIndex.GetStats();

            // ----- Remoções -----
            log("Removendo registros...");
            var victims = SampleRecords(copyReader, random, ModificationCount, r => r.Key);

            double deleteFileMs = 0, deleteIndexMs = 0;
            var deleted = 0;
            foreach (var victim in victims)
            {
                var t0 = Stopwatch.GetTimestamp();
                var location = copyReader.TryDeleteReturningLocation(victim.Key);
                var t1 = Stopwatch.GetTimestamp();

                if (location != null)
                {
                    copyIndex.NotifyDeleted(location.Value);
                    deleted++;
                }

                var t2 = Stopwatch.GetTimestamp();
                deleteFileMs += Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds;
                deleteIndexMs += Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds;
            }

            var statsAfterDeleteModify = copyIndex.GetStats();
            var deleteQueryOk = QueryMatchesExhaustive(copyIndex, victims);

            log("Recriando o índice hash após as remoções...");
            var deleteRebuildMs = copyIndex.Build().TotalMilliseconds;
            var statsAfterDeleteRebuild = copyIndex.GetStats();

            var inserted = templates.Count;
            report.AppendLine($"Feito numa cópia do arquivo. \"Modificar\" atualiza só as entradas afetadas; \"recriar\" lê o arquivo inteiro de novo. A última coluna é uma estimativa: tempo de recriação × quantidade de operações.");
            report.AppendLine();
            AppendTable(report,
                ["Operação", "Registros", "Arquivo de dados (total)", "Índice hash: modificar (total)", "Índice hash: modificar (por registro)", "Índice hash: recriar (1 vez)", "Recriar a cada operação (estimado)"],
                [
                    ["Inclusão", inserted.ToString(), FormatMs(insertFileMs), FormatMs(insertIndexMs), FormatMs(inserted > 0 ? insertIndexMs / inserted : 0), FormatMs(insertRebuildMs), FormatMs(insertRebuildMs * inserted)],
                    ["Remoção", deleted.ToString(), FormatMs(deleteFileMs), FormatMs(deleteIndexMs), FormatMs(deleted > 0 ? deleteIndexMs / deleted : 0), FormatMs(deleteRebuildMs), FormatMs(deleteRebuildMs * deleted)]
                ]);

            report.AppendLine("Verificação de consistência (o índice modificado deve ficar igual ao recriado):");
            report.AppendLine();
            report.AppendLine($"- Após inclusões: registros indexados {statsAfterInsertModify.RecordCount:N0} (modificado) x {statsAfterInsertRebuild.RecordCount:N0} (recriado), valores distintos {statsAfterInsertModify.KeyCount:N0} x {statsAfterInsertRebuild.KeyCount:N0} → {(Same(statsAfterInsertModify, statsAfterInsertRebuild) ? "consistente" : "**INCONSISTENTE**")}.");
            report.AppendLine($"- Após remoções: registros indexados {statsAfterDeleteModify.RecordCount:N0} (modificado) x {statsAfterDeleteRebuild.RecordCount:N0} (recriado), valores distintos {statsAfterDeleteModify.KeyCount:N0} x {statsAfterDeleteRebuild.KeyCount:N0} → {(Same(statsAfterDeleteModify, statsAfterDeleteRebuild) ? "consistente" : "**INCONSISTENTE**")}.");
            report.AppendLine($"- Consulta por hash x busca exaustiva depois das modificações: inclusões {(insertQueryOk ? "conferem" : "**DIVERGEM**")}, remoções {(deleteQueryOk ? "conferem" : "**DIVERGEM**")}.");
            report.AppendLine();
        }
        finally
        {
            TryDeleteFile(tempPath);
            TryDeleteFile(Path.ChangeExtension(tempPath, ".idx"));
        }
    }

    // Confere, para o valor da coluna de alguns registros, se o índice hash devolve o mesmo que a busca exaustiva.
    private static bool QueryMatchesExhaustive(IColumnHashIndex<TRecord> index, List<TRecord> records)
    {
        foreach (var record in records.Take(3))
        {
            var value = index.GetValue(record);
            if (index.SearchByHash(value).Count != index.SearchExhaustive(value).Count)
                return false;
        }

        return true;
    }

    private static bool Same(HashIndexStats modified, HashIndexStats rebuilt)
        => modified.RecordCount == rebuilt.RecordCount && modified.KeyCount == rebuilt.KeyCount;

    // Sorteia registros (não removidos) do arquivo, sem repetir o valor retornado por distinctBy.
    private static List<TRecord> SampleRecords(TableReader<TRecord, TKey> reader, Random random, int count, Func<TRecord, object> distinctBy)
    {
        var result = new List<TRecord>();
        var seen = new HashSet<object>();
        var total = reader.PhysicalRecordsCount;

        if (total == 0)
            return result;

        for (var attempt = 0; attempt < count * 50 && result.Count < count; attempt++)
        {
            var record = reader.ReadRecordNumber(random.NextInt64(total));

            if (FlagsHelper.RecordIsDeleted(record) || !seen.Add(distinctBy(record)))
                continue;

            result.Add(record);
        }

        return result;
    }

    private static double MeasureMs(int repeats, bool warmUp, Action action)
    {
        if (warmUp)
            action();

        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < repeats; i++)
            action();

        return Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeats;
    }

    // Abre a origem permitindo que o leitor principal continue com o arquivo aberto para escrita.
    private static void CopyFile(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string FormatMs(double milliseconds)
        => $"{milliseconds:N4} ms";

    private static void AppendTable(StringBuilder builder, string[] headers, IEnumerable<string[]> rows)
    {
        builder.AppendLine("| " + string.Join(" | ", headers) + " |");
        builder.AppendLine("|" + string.Concat(headers.Select(_ => " --- |")));

        foreach (var row in rows)
            builder.AppendLine("| " + string.Join(" | ", row) + " |");

        builder.AppendLine();
    }
}
