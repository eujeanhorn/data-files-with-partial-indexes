using ECommerceDatabase.Benchmarks;
using ECommerceDatabase.Consoles;
using ECommerceDatabase.Forms;
using ECommerceDatabase.Forms.Fields.Implementations;
using ECommerceDatabase.Imports;
using ECommerceDatabase.Indexes;
using ECommerceDatabase.MemoryIndexes;
using ECommerceDatabase.Menus;
using ECommerceDatabase.Products.Domain;
using ECommerceDatabase.Products.Indexes;
using ECommerceDatabase.Products.Models;
using ECommerceDatabase.Products.TableReaders;
using ECommerceDatabase.TeableViewers;
using ECommerceDatabase.Timing;
using System.Globalization;
using System.Text;

namespace ECommerceDatabase.Products.Menus;

public static class ProductsMenu
{
    // Quantidade de execuções de cada consulta na comparação (o tempo exibido é a média).
    private const int ComparisonRepetitions = 10;
    private const string TreeIndexNotBuiltMessage = "O índice árvore B+ ainda não foi criado (opção 9).";

    public static Menu Create(ProductsTableReader productsTableReader, string dataFilePath)
    {
        var treeIndex = new TreeIndex<Product, int>(productsTableReader);
        var productForm = BuildProductForm();
        var productSearchForm = BuildProductSearchForm();
        var importForm = BuildImportForm();
        var comparisonForm = BuildComparisonForm();

        // Índices hash em memória (): ficam em dia quando registros são inseridos/removidos por este menu.
        var hashColumns = ProductsHashIndexes.Create(productsTableReader);
        var hashMenu = HashIndexMenu.Create("Índices hash em memória (Produtos)", hashColumns, ProductsHashIndexes.Describe);
        var benchmark = new IndexBenchmark<Product, int>(
            "Produtos",
            "produtos",
            dataFilePath,
            productsTableReader,
            path => new ProductsTableReader(path),
            ProductsHashIndexes.Create,
            ProductsHashIndexes.CreateNewProduct);

        return new Menu("Produtos", '-')
            .AddOption(1, "Inserir dados iniciais", () =>
            {
                var importData = importForm.Run();
                return new(CreateInitialData(importData.FilePath, productsTableReader, treeIndex, hashColumns));
            })
            .AddOption(2, "Mostrar dados", () =>
            {
                ShowProducts(productsTableReader);
                return new(null);
            })
            .AddOption(3, "Pesquisa direto no arquivo de dados", () =>
            {
                var searchData = productSearchForm.Run();
                var (record, elapsed) = Chronometer.Measure(() => productsTableReader.TryGetRecord(searchData.ProductID));
                ShowSearchResult(record, $"Tempo da pesquisa direto no arquivo: {Chronometer.Format(elapsed)}");
                return new(null);
            })
            .AddOption(4, "Pesquisa usando índice parcial", () =>
            {
                var searchData = productSearchForm.Run();
                var (_, loadElapsed) = Chronometer.Measure(productsTableReader.LoadPartialIndex);
                var (record, elapsed) = Chronometer.Measure(() => productsTableReader.TryGetRecordByIndex(searchData.ProductID));
                ShowSearchResult(record,
                    $"Tempo de carregamento do índice parcial: {Chronometer.Format(loadElapsed)}",
                    $"Tempo da pesquisa usando o índice parcial: {Chronometer.Format(elapsed)}");
                return new(null);
            })
            .AddOption(5, "Inserir registro", () =>
            {
                var productData = productForm.Run();
                return new(SaveNewProduct(productData, productsTableReader, treeIndex, hashColumns));
            })
            .AddOption(6, "Remover registro", () =>
            {
                var searchData = productSearchForm.Run();
                return new(DeleteProduct(searchData.ProductID, productsTableReader, treeIndex, hashColumns));
            })
            .AddOption(7, "Índices hash em memória ()", () =>
            {
                hashMenu.Run();
                return new(null);
            })
            .AddOption(8, "Experimentos de desempenho dos índices ()", () =>
            {
                benchmark.RunInteractive();
                return new(null);
            })
            .AddOption(9, "Criar índice em memória (árvore B+)", () =>
                new(BuildTreeIndex(treeIndex)))
            .AddOption(10, "Pesquisa usando índice em memória (árvore B+)", () =>
            {
                if (!treeIndex.IsBuilt)
                    return new(TreeIndexNotBuiltMessage);

                var searchData = productSearchForm.Run();
                var (record, elapsed) = Chronometer.Measure(() => treeIndex.TryGetRecord(searchData.ProductID));
                ShowSearchResult(record, $"Tempo da pesquisa usando a árvore B+ (busca + leitura do registro): {Chronometer.Format(elapsed)}");
                return new(null);
            })
            .AddOption(11, "Comparar consultas (índice parcial x árvore B+)", () =>
            {
                if (!treeIndex.IsBuilt)
                    return new(TreeIndexNotBuiltMessage);

                var comparisonData = comparisonForm.Run();
                return new(CompareQueries(comparisonData.ProductIDs, productsTableReader, treeIndex));
            })
            .AddOption(0, "Voltar", null);
    }

    private static string? CreateInitialData(string csvFilePath, ProductsTableReader productsTableReader, TreeIndex<Product, int> treeIndex, IReadOnlyList<IColumnHashIndex<Product>> hashColumns)
    {
        if (string.IsNullOrEmpty(csvFilePath))
            return null;

        if (!File.Exists(csvFilePath))
            return "Arquivo não encontrado.";

        if (!ConsoleUtils.Confirm("Os dados atuais de produtos serão substituídos. Continuar?"))
            return null;

        Console.WriteLine("Importando...");

        // Cada produto aparece em vários eventos: mantém a primeira ocorrência.
        var products = new Dictionary<int, Product>();
        foreach (var line in EventsCsvReader.ReadLines(csvFilePath))
            products.TryAdd(line.ProductID, new Product(line.ProductID, line.CategoryID, line.CategoryCode, line.Brand, line.Price, 0, 0));

        var count = productsTableReader.ReplaceAll(products.Values.OrderBy(p => p.ID));

        // O arquivo foi substituído: as posições guardadas nos índices em memória não valem mais.
        treeIndex.Invalidate();
        foreach (var column in hashColumns)
            column.Invalidate();

        return $"{count} produtos importados. Os índices em memória devem ser criados novamente.";
    }

    private static string BuildTreeIndex(TreeIndex<Product, int> treeIndex)
    {
        Console.Clear();
        Console.WriteLine();
        Console.WriteLine("Criando índice em memória...");

        var (tree, elapsed) = Chronometer.Measure(treeIndex.Build);
        var statistics = tree.GetStatistics();

        return new StringBuilder()
            .AppendLine($"Índice árvore B+ criado em {Chronometer.Format(elapsed)}.")
            .AppendLine($"- Tamanho do bloco/página: {TreeIndex<Product, int>.BlockSize} bytes")
            .AppendLine($"- Máximo de chaves por nodo: {statistics.MaxKeys} (mínimo {tree.MinKeys}, exceto na raiz)")
            .AppendLine($"- Chaves indexadas: {statistics.Count}")
            .AppendLine($"- Altura: {statistics.Height}")
            .AppendLine($"- Nodos internos: {statistics.InternalNodes}")
            .AppendLine($"- Folhas: {statistics.LeafNodes} (ocupação média {statistics.AverageLeafFill:P1})")
            .ToString();
    }

    private static string SaveNewProduct(ProductFormData productData, ProductsTableReader productsTableReader, TreeIndex<Product, int> treeIndex, IReadOnlyList<IColumnHashIndex<Product>> hashColumns)
    {
        var id = (productsTableReader.GetLast()?.ID ?? 0) + 1;
        var product = new Product(id, productData.CategoryID, productData.CategoryCode, productData.Brand, productData.Price, 0, 0);

        var (insertResult, fileElapsed) = Chronometer.Measure(() => productsTableReader.Insert(product));

        var message = new StringBuilder()
            .AppendLine($"Produto criado com ID {product.ID}.")
            .AppendLine($"- Tempo de inclusão no arquivo de dados: {Chronometer.Format(fileElapsed)}");

        AppendHashUpdateTime(message, hashColumns, column => column.NotifyInserted(product, insertResult));
        AppendTreeUpdateTimes(message, treeIndex, () => treeIndex.ApplyInsert(product.ID, insertResult));
        return message.ToString();
    }

    private static string DeleteProduct(int productID, ProductsTableReader productsTableReader, TreeIndex<Product, int> treeIndex, IReadOnlyList<IColumnHashIndex<Product>> hashColumns)
    {
        var (removed, fileElapsed) = Chronometer.Measure(() => productsTableReader.TryDeleteReturningLocation(productID));
        if (removed == null)
            return $"Produto não encontrado (tempo da tentativa: {Chronometer.Format(fileElapsed)}).";

        var message = new StringBuilder()
            .AppendLine("Produto removido.")
            .AppendLine($"- Tempo de remoção no arquivo de dados: {Chronometer.Format(fileElapsed)}");

        AppendHashUpdateTime(message, hashColumns, column => column.NotifyDeleted(removed.Value));
        AppendTreeUpdateTimes(message, treeIndex, () => treeIndex.ApplyDelete(productID));
        return message.ToString();
    }

    // Mantém os índices hash já criados em dia (modificação incremental) e mostra o tempo gasto.
    private static void AppendHashUpdateTime(StringBuilder message, IReadOnlyList<IColumnHashIndex<Product>> hashColumns, Action<IColumnHashIndex<Product>> modifyColumn)
    {
        var builtColumns = hashColumns.Where(c => c.IsBuilt).ToList();
        if (builtColumns.Count == 0)
            return;

        var elapsed = Chronometer.Measure(() => builtColumns.ForEach(modifyColumn));
        message.AppendLine($"- Tempo de modificação dos índices hash ({string.Join(", ", builtColumns.Select(c => c.ColumnName))}): {Chronometer.Format(elapsed)}");
    }

    // Mede a modificação da árvore existente e, para comparação, a recriação completa do índice.
    private static void AppendTreeUpdateTimes(StringBuilder message, TreeIndex<Product, int> treeIndex, Action modifyTree)
    {
        if (!treeIndex.IsBuilt)
        {
            message.AppendLine("- Índice árvore B+ não criado: nada a atualizar (opção 9 cria o índice).");
            return;
        }

        var modifyElapsed = Chronometer.Measure(modifyTree);
        var (_, rebuildElapsed) = Chronometer.Measure(treeIndex.Build);

        message
            .AppendLine($"- Tempo de modificação da árvore B+: {Chronometer.Format(modifyElapsed)}")
            .AppendLine($"- Tempo de recriação da árvore B+: {Chronometer.Format(rebuildElapsed)}");
    }

    private static string? CompareQueries(string productIDsInput, ProductsTableReader productsTableReader, TreeIndex<Product, int> treeIndex)
    {
        var keys = string.IsNullOrWhiteSpace(productIDsInput)
            ? PickSampleKeys(treeIndex.Tree!)
            : ParseKeys(productIDsInput);

        if (keys == null)
            return "IDs inválidos. Informe números inteiros separados por vírgula ou espaço.";

        if (keys.Count == 0)
            return "Não há produtos para consultar.";

        Console.Clear();
        Console.WriteLine();
        Console.WriteLine("Executando consultas...");

        // Garante que o tempo de criação do índice parcial não entre nas consultas.
        productsTableReader.LoadPartialIndex();

        var rows = new List<ComparisonRow>();
        foreach (var key in keys)
        {
            var (found, direct) = Chronometer.MeasureAverage(() => productsTableReader.TryGetRecord(key) != null, ComparisonRepetitions);
            var (_, partial) = Chronometer.MeasureAverage(() => productsTableReader.TryGetRecordByIndex(key) != null, ComparisonRepetitions);
            var (_, treeOnly) = Chronometer.MeasureAverage(() => treeIndex.TryGetPosition(key, out _), ComparisonRepetitions);
            var (_, treeWithRead) = Chronometer.MeasureAverage(() => treeIndex.TryGetRecord(key) != null, ComparisonRepetitions);

            rows.Add(new(key, found, direct, partial, treeOnly, treeWithRead));
        }

        ShowComparison(rows);
        return null;
    }

    // Consultas automáticas: primeiro, um terço, dois terços e último produto, mais um ID inexistente.
    private static List<int> PickSampleKeys(BPlusTree<int> tree)
    {
        var allKeys = tree.EnumerateAll().Select(e => e.Key).ToList();
        if (allKeys.Count == 0)
            return [];

        var last = allKeys.Count - 1;
        return
        [
            allKeys[0],
            allKeys[last / 3],
            allKeys[2 * last / 3],
            allKeys[last],
            allKeys[last] == int.MaxValue ? 0 : allKeys[last] + 1,
        ];
    }

    private static List<int>? ParseKeys(string input)
    {
        var keys = new List<int>();
        foreach (var part in input.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var key))
                return null;

            keys.Add(key);
        }

        return keys;
    }

    private static void ShowComparison(List<ComparisonRow> rows)
    {
        const string format = "{0,-12} | {1,-10} | {2,18} | {3,18} | {4,18} | {5,22}";

        Console.Clear();
        Console.WriteLine();
        Console.WriteLine("Comparação de consultas (tempo médio de {0} execuções de cada consulta)", ComparisonRepetitions);
        Console.WriteLine();

        var header = string.Format(format, "ID", "Encontrado", "Direto no arquivo", "Índice parcial", "Árvore B+ (busca)", "Árvore B+ (+ leitura)");
        Console.WriteLine(header);
        Console.WriteLine(new string('-', header.Length));

        foreach (var row in rows)
            Console.WriteLine(format,
                row.Key,
                row.Found ? "Sim" : "Não",
                Chronometer.Format(row.Direct),
                Chronometer.Format(row.Partial),
                Chronometer.Format(row.TreeOnly),
                Chronometer.Format(row.TreeWithRead));

        Console.WriteLine(new string('-', header.Length));
        Console.WriteLine(format,
            "Média",
            string.Empty,
            Chronometer.Format(Average(rows, r => r.Direct)),
            Chronometer.Format(Average(rows, r => r.Partial)),
            Chronometer.Format(Average(rows, r => r.TreeOnly)),
            Chronometer.Format(Average(rows, r => r.TreeWithRead)));

        Console.WriteLine();
        Console.WriteLine("Árvore B+ (busca): só a busca em memória da posição do registro.");
        Console.WriteLine("Árvore B+ (+ leitura): busca em memória mais a leitura do registro no arquivo de dados.");
        Console.WriteLine();
        Console.WriteLine("Pressione qualquer tecla para continuar.");
        ConsoleUtils.WaitForAnyKey();
    }

    private static TimeSpan Average(List<ComparisonRow> rows, Func<ComparisonRow, TimeSpan> selector)
        => TimeSpan.FromTicks((long)rows.Average(r => selector(r).Ticks));

    private static void ShowSearchResult(Product? record, params string[] timingLines)
    {
        Console.Clear();
        Console.WriteLine();

        if (record == null)
        {
            Console.WriteLine("Registro não encontrado.");
            Console.WriteLine("------------------------");
        }
        else
        {
            Console.WriteLine("Registro encontrado:");
            Console.WriteLine("--------------------");
            Console.WriteLine("- ID: {0}", record.ID);
            Console.WriteLine("- ID categoria: {0}", record.CategoryID);
            Console.WriteLine("- Categoria: {0}", record.CategoryCode);
            Console.WriteLine("- Marca: {0}", record.Brand);
            Console.WriteLine("- Preço: {0}", record.Price);
        }

        Console.WriteLine();
        foreach (var line in timingLines)
            Console.WriteLine(line);

        Console.WriteLine();
        Console.WriteLine("Pressione qualquer tecla para continuar.");
        ConsoleUtils.WaitForAnyKey();
    }

    private static void ShowProducts(ProductsTableReader productsTableReader)
    {
        const int recordsPerPage = 10;
        var pages = productsTableReader.GetAllPaginated(recordsPerPage);

        new TableViewer<Product>()
            .AddColumn("ID", p => p.ID.ToString(), 10)
            .AddColumn("ID categoria", p => p.CategoryID.ToString(), 30)
            .AddColumn("Categoria", p => p.CategoryCode, 38)
            .AddColumn("Marca", p => p.Brand, 32)
            .AddColumn("Preço", p => p.Price.ToString(), 10)
            .Run(pages, recordsPerPage);
    }

    private static Form<ProductFormData> BuildProductForm()
        => Form.Create<ProductFormData>()
            .AddField(new LongFormField<ProductFormData>("Informe o ID da categoria do produto", p => p.CategoryID, minValue: 1))
            .AddField(new StringFormField<ProductFormData>("Informe o código da categoria do produto", p => p.CategoryCode, maxLength: Product.CategoryCodeLength, optional: true))
            .AddField(new StringFormField<ProductFormData>("Informe a marca", p => p.Brand, maxLength: Product.BrandLength))
            .AddField(new DoubleFormField<ProductFormData>("Informe o preço", p => p.Price, minValue: 0));

    private static Form<ProductSearchFormData> BuildProductSearchForm()
        => Form.Create<ProductSearchFormData>()
            .AddField(new IntFormField<ProductSearchFormData>("Informe o ID do produto", p => p.ProductID, minValue: 1, optional: true));

    private static Form<ImportFormData> BuildImportForm()
        => Form.Create<ImportFormData>()
            .AddField(new StringFormField<ImportFormData>("Informe o caminho do arquivo CSV", p => p.FilePath, optional: true));

    private static Form<ProductQueryComparisonFormData> BuildComparisonForm()
        => Form.Create<ProductQueryComparisonFormData>()
            .AddField(new StringFormField<ProductQueryComparisonFormData>(
                "Informe os IDs dos produtos separados por vírgula (vazio = 5 consultas automáticas)", p => p.ProductIDs, optional: true));

    private sealed record ComparisonRow(int Key, bool Found, TimeSpan Direct, TimeSpan Partial, TimeSpan TreeOnly, TimeSpan TreeWithRead);
}
