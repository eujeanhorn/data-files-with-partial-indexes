using ECommerceDatabase.Indexes;
using ECommerceDatabase.TableReaders;
using ECommerceDatabase.UserSessions.Domain;

namespace ECommerceDatabase.UserSessions.Indexes;

// Colunas de Sessões que não são a chave de ordenação (user_session) e que podem ganhar um índice hash.
internal static class UserSessionsHashIndexes
{
    public static IReadOnlyList<IColumnHashIndex<UserSession>> Create(TableReader<UserSession, string> reader)
        => [
            new ColumnHashIndex<UserSession, string, int>(
                reader, "ID do usuário", s => s.UserID, HashFunctions.ForInt32,
                (string text, out int value) => int.TryParse(text, out value)),

            new ColumnHashIndex<UserSession, string, int>(
                reader, "ID do produto", s => s.ProductID, HashFunctions.ForInt32,
                (string text, out int value) => int.TryParse(text, out value))
        ];

    // Nova sessão para o experimento de inclusão: ID novo (GUID) e demais valores copiados de uma sessão existente.
    public static UserSession CreateNewSession(TableReader<UserSession, string> reader, UserSession template)
        => new(
            Guid.NewGuid().ToString(),
            template.UserID,
            template.ProductID,
            template.EventType,
            template.EventTime,
            0,
            0);

    public static string Describe(UserSession s)
        => $"sessão {s.ID} | {s.EventType} | produto {s.ProductID} | usuário {s.UserID} | {s.EventTime}";
}
