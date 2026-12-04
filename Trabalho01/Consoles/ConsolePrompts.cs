using ECommerceDatabase.Indexes;

namespace ECommerceDatabase.Consoles;

public static class ConsolePrompts
{
    // Lista as colunas e pede ao usuário que escolha uma. Retorna a posição na lista, ou null se cancelar.
    public static int? AskColumn<TRecord>(string title, IReadOnlyList<IColumnHashIndex<TRecord>> columns, bool showBuiltStatus = true)
        where TRecord : class
    {
        string? lastMessage = null;

        while (true)
        {
            Console.Clear();
            Console.WriteLine();
            Console.WriteLine(title);
            Console.WriteLine();

            for (var i = 0; i < columns.Count; i++)
            {
                var status = showBuiltStatus && columns[i].IsBuilt ? " (índice criado)" : string.Empty;
                Console.WriteLine("{0} - {1}{2}", i + 1, columns[i].ColumnName, status);
            }

            Console.WriteLine("0 - Cancelar");
            Console.WriteLine();

            if (lastMessage != null)
                Console.WriteLine(lastMessage);

            Console.Write("Selecione a coluna: ");
            var input = Console.ReadLine();

            if (string.IsNullOrWhiteSpace(input) || input.Trim() == "0")
                return null;

            if (int.TryParse(input, out var selected) && selected >= 1 && selected <= columns.Count)
                return selected - 1;

            lastMessage = "Opção inválida.";
        }
    }

    // Pede o valor a pesquisar e converte para o tipo da coluna. Retorna null se o usuário cancelar (entrada vazia).
    public static object? AskColumnValue<TRecord>(IColumnHashIndex<TRecord> column) where TRecord : class
    {
        string? lastMessage = null;

        while (true)
        {
            Console.Clear();
            Console.WriteLine();

            if (lastMessage != null)
                Console.WriteLine(lastMessage);

            Console.Write("Informe o valor de \"{0}\" a pesquisar (vazio para cancelar): ", column.ColumnName);
            var input = Console.ReadLine();

            if (string.IsNullOrEmpty(input))
                return null;

            if (column.TryParseValue(input, out var value))
                return value;

            lastMessage = "Valor inválido para essa coluna.";
        }
    }
}
