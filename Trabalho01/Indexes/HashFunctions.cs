using System.Text;

namespace ECommerceDatabase.Indexes;

// Funções de hash usadas pelo índice. Todas terminam com um "misturador" de bits (avalanche):
// como a tabela tem tamanho potência de 2 e o bucket é escolhido pelos bits de baixa ordem,
// sem essa mistura chaves sequenciais (ex.: ids 1, 2, 3...) cairiam em buckets vizinhos e
// chaves com padrões parecidos (ex.: marcas com o mesmo sufixo) colidiriam demais.
public static class HashFunctions
{
    public static int ForInt32(int value)
        => (int)Mix32((uint)value);

    // Finalizador do MurmurHash3 (64 bits), dobrado para 32 bits.
    public static int ForInt64(long value)
    {
        var x = (ulong)value;
        x ^= x >> 33;
        x *= 0xff51afd7ed558ccdUL;
        x ^= x >> 33;
        x *= 0xc4ceb9fe1a85ec53UL;
        x ^= x >> 33;
        return (int)(x ^ (x >> 32));
    }

    // FNV-1a (32 bits) sobre os caracteres, seguido do misturador.
    public static int ForString(string value)
    {
        var hash = 2166136261u;

        foreach (var character in value)
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return (int)Mix32(hash);
    }

    // Finalizador do MurmurHash3 (32 bits).
    private static uint Mix32(uint h)
    {
        h ^= h >> 16;
        h *= 0x85ebca6bu;
        h ^= h >> 13;
        h *= 0xc2b2ae35u;
        h ^= h >> 16;
        return h;
    }
}
