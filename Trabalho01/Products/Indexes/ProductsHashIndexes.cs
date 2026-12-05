using ECommerceDatabase.Indexes;
using ECommerceDatabase.Products.Domain;
using ECommerceDatabase.TableReaders;

namespace ECommerceDatabase.Products.Indexes;

// Colunas de Produtos que não são a chave de ordenação (product_id) e que podem ganhar um índice hash.
public static class ProductsHashIndexes
{
    public static IReadOnlyList<IColumnHashIndex<Product>> Create(TableReader<Product, int> reader)
        => [
            new ColumnHashIndex<Product, int, string>(
                reader, "Marca", p => p.Brand, HashFunctions.ForString,
                (string text, out string value) => { value = text; return true; }),

            new ColumnHashIndex<Product, int, long>(
                reader, "ID da categoria", p => p.CategoryID, HashFunctions.ForInt64,
                (string text, out long value) => long.TryParse(text, out value)),

            new ColumnHashIndex<Product, int, string>(
                reader, "Código da categoria", p => p.CategoryCode, HashFunctions.ForString,
                (string text, out string value) => { value = text; return true; })
        ];

    // Novo produto para o experimento de inclusão: ID inédito (maior que o último) e demais valores copiados de um produto existente.
    public static Product CreateNewProduct(TableReader<Product, int> reader, Product template)
        => new(
            (reader.GetLast()?.ID ?? 0) + 1,
            template.CategoryID,
            template.CategoryCode,
            template.Brand,
            template.Price,
            0,
            0);

    public static string Describe(Product p)
        => $"ID {p.ID} | categoria {p.CategoryID} | {p.CategoryCode} | marca {p.Brand} | preço {p.Price}";
}
