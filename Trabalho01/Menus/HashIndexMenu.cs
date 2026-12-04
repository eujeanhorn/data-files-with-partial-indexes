using ECommerceDatabase.Consoles;
using ECommerceDatabase.Indexes;
using System.Diagnostics;

namespace ECommerceDatabase.Menus;

// Submenu (igual para qualquer tabela) para criar e usar os índices hash em memória.
public static class HashIndexMenu
{
    private const int MaxRecordsShown = 10;

    public static Menu Create<TRecord>(string title, IReadOnlyList<IColumnHashIndex<TRecord>> columns, Func<TRecord, string> describeRecord)
        where TRecord : class
    {
        return new Menu(title, '-')
            .AddOption(1, "Criar (ou recriar) índice hash de uma coluna", () =>
            {
                var column = AskColumn(columns, "Em qual coluna criar o índice hash?");
                if (column == null)
                    return new(null);

                Console.Clear();
                Console.WriteLine();
                Console.WriteLine("Criando o índice hash da coluna \"{0}\"...", column.ColumnName);

                var elapsed = column.Build();

                Console.WriteLine("Índice criado em {0:N4} ms.", elapsed.TotalMilliseconds);
                Console.WriteLine(column.GetStats());
                WaitToContinue();
                return new(null);
            })
            .AddOption(2, "Mostrar estatísticas de um índice hash", () =>
            {
                var column = AskColumn(columns, "De qual coluna mostrar as estatísticas?");
                if (column == null)
                    return new(null);

                if (!column.IsBuilt)
                    return new("O índice dessa coluna ainda não foi criado (opção 1).");

                Console.Clear();
                Console.WriteLine();
                Console.WriteLine("Coluna: {0}", column.ColumnName);
                Console.WriteLine(column.GetStats());
                WaitToContinue();
                return new(null);
            })
            .AddOption(3, "Pesquisar usando índice hash", () =>
            {
                var column = AskColumn(columns, "Em qual coluna pesquisar?");
                if (column == null)
                    return new(null);

                if (!column.IsBuilt)
                    return new("O índice dessa coluna ainda não foi criado (opção 1).");

                var value = ConsolePrompts.AskColumnValue(column);
                if (value == null)
                    return new(null);

                var (records, elapsed) = Measure(() => column.SearchByHash(value));
                ShowSearchResult("Pesquisa com índice hash", column, value, records, elapsed, describeRecord);
                return new(null);
            })
            .AddOption(4, "Pesquisar direto no arquivo (busca exaustiva)", () =>
            {
                var column = AskColumn(columns, "Em qual coluna pesquisar?", showBuiltStatus: false);
                if (column == null)
                    return new(null);

                var value = ConsolePrompts.AskColumnValue(column);
                if (value == null)
                    return new(null);

                var (records, elapsed) = Measure(() => column.SearchExhaustive(value));
                ShowSearchResult("Pesquisa exaustiva no arquivo de dados", column, value, records, elapsed, describeRecord);
                return new(null);
            })
            .AddOption(5, "Comparar: índice hash x busca exaustiva", () =>
            {
                var column = AskColumn(columns, "Em qual coluna pesquisar?");
                if (column == null)
                    return new(null);

                if (!column.IsBuilt)
                    return new("O índice dessa coluna ainda não foi criado (opção 1).");

                var value = ConsolePrompts.AskColumnValue(column);
                if (value == null)
                    return new(null);

                var (exhaustive, exhaustiveTime) = Measure(() => column.SearchExhaustive(value));
                var (byHash, hashTime) = Measure(() => column.SearchByHash(value));

                Console.Clear();
                Console.WriteLine();
                Console.WriteLine("Coluna: {0} | Valor: {1}", column.ColumnName, value);
                Console.WriteLine("-----------------------------------------");
                Console.WriteLine("Busca exaustiva: {0:N0} registro(s) em {1:N4} ms", exhaustive.Count, exhaustiveTime.TotalMilliseconds);
                Console.WriteLine("Índice hash:     {0:N0} registro(s) em {1:N4} ms", byHash.Count, hashTime.TotalMilliseconds);

                if (hashTime.TotalMilliseconds > 0)
                    Console.WriteLine("Ganho: {0:N1}x", exhaustiveTime.TotalMilliseconds / hashTime.TotalMilliseconds);

                if (exhaustive.Count != byHash.Count)
                    Console.WriteLine("ATENÇÃO: as quantidades encontradas são diferentes.");

                Console.WriteLine();
                Console.WriteLine("(tempo de uma única execução; os experimentos do menu do  fazem médias)");
                WaitToContinue();
                return new(null);
            })
            .AddOption(0, "Voltar", null);
    }

    private static IColumnHashIndex<TRecord>? AskColumn<TRecord>(IReadOnlyList<IColumnHashIndex<TRecord>> columns, string title, bool showBuiltStatus = true)
        where TRecord : class
    {
        var position = ConsolePrompts.AskColumn(title, columns, showBuiltStatus);
        return position == null ? null : columns[position.Value];
    }

    private static (List<TRecord> Records, TimeSpan Elapsed) Measure<TRecord>(Func<List<TRecord>> search)
    {
        var start = Stopwatch.GetTimestamp();
        var records = search();
        return (records, Stopwatch.GetElapsedTime(start));
    }

    private static void ShowSearchResult<TRecord>(
        string title,
        IColumnHashIndex<TRecord> column,
        object value,
        List<TRecord> records,
        TimeSpan elapsed,
        Func<TRecord, string> describeRecord)
        where TRecord : class
    {
        Console.Clear();
        Console.WriteLine();
        Console.WriteLine("{0} | {1} = {2}", title, column.ColumnName, value);
        Console.WriteLine("-----------------------------------------");
        Console.WriteLine("{0:N0} registro(s) encontrado(s) em {1:N4} ms.", records.Count, elapsed.TotalMilliseconds);
        Console.WriteLine();

        foreach (var record in records.Take(MaxRecordsShown))
            Console.WriteLine("- {0}", describeRecord(record));

        if (records.Count > MaxRecordsShown)
            Console.WriteLine("... e mais {0:N0}.", records.Count - MaxRecordsShown);

        WaitToContinue();
    }

    private static void WaitToContinue()
    {
        Console.WriteLine();
        Console.WriteLine("Pressione qualquer tecla para continuar.");
        ConsoleUtils.WaitForAnyKey();
    }
}
