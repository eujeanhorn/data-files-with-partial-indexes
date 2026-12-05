using ECommerceDatabase.Menus;
using ECommerceDatabase.Menus.Options;
using ECommerceDatabase.Products.Menus;
using ECommerceDatabase.Products.TableReaders;
using ECommerceDatabase.UserSessions.Menus;
using ECommerceDatabase.UserSessions.TableReaders;

namespace ECommerceDatabase;

public static class Program
{
    public static void Main()
    {
        const string productsFilePath = "data\\products.bin";
        const string userSessionsFilePath = "data\\user_sessions.bin";

        // Os arquivos .bin são criados se não existirem, mas a pasta precisa existir.
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(productsFilePath))!);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(userSessionsFilePath))!);

        using var productsTableReader = new ProductsTableReader(productsFilePath);
        using var userSessionTableReader = new UserSessionsTableReader(userSessionsFilePath);

        var productsMenu = ProductsMenu.Create(productsTableReader, productsFilePath);
        var userSessionsMenu = UserSessionsMenu.Create(userSessionTableReader, userSessionsFilePath);

        new Menu("Menu principal")
            .AddOption(1, "Produtos", () =>
            {
                productsMenu.Run();
                return new MenuOptionExecutionDetails(null);
            })
            .AddOption(2, "Sessões dos usuários", () =>
            {
                userSessionsMenu.Run();
                return new MenuOptionExecutionDetails(null);
            })
            .AddOption(0, "Sair", null)
            .Run();
    }
}
