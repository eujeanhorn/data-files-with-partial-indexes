using ECommerceDatabase.TableReaders;
using ECommerceDatabase.TableReaders.Models;

namespace ECommerceDatabase.MemoryIndexes;

// Índice em memória (árvore B+) sobre a chave de ordenação de uma tabela.
// Cada chave da árvore aponta para a posição (em bytes) do registro no arquivo de dados.
public sealed class TreeIndex<TRecord, TKey> where TRecord : class, ITableRecord<TKey> where TKey : IComparable<TKey>
{
    // Tamanho do bloco/página usado para definir a ordem da árvore.
    public const int BlockSize = 4096;

    private readonly TableReader<TRecord, TKey> _tableReader;

    public BPlusTree<TKey>? Tree { get; private set; }
    public bool IsBuilt => Tree != null;
    public int MaxKeysPerNode => BPlusTree<TKey>.CalculateMaxKeys(BlockSize, _tableReader.KeySizeInBytes);

    public TreeIndex(TableReader<TRecord, TKey> tableReader)
    {
        _tableReader = tableReader;
    }

    // Lê o arquivo de dados na ordem da chave e insere cada (chave, posição) na árvore.
    public BPlusTree<TKey> Build()
    {
        var tree = new BPlusTree<TKey>(MaxKeysPerNode);
        foreach (var (key, position) in _tableReader.GetAllKeysWithPositions())
            tree.Upsert(key, position);

        Tree = tree;
        return tree;
    }

    public void Invalidate()
        => Tree = null;

    public bool TryGetPosition(TKey key, out long position)
    {
        position = default;
        return Tree != null && Tree.TryGetValue(key, out position);
    }

    public TRecord? TryGetRecord(TKey key)
        => TryGetPosition(key, out var position) ? _tableReader.TryGetRecordAt(position) : null;

    // Atualiza a árvore após uma inclusão no arquivo de dados.
    public void ApplyInsert(TKey key, InsertResult insertResult)
    {
        if (Tree == null)
            return;

        // Se a inserção moveu um registro (novo registro virou o primeiro da tabela), corrige a posição dele.
        if (insertResult.Moved is { } moved && _tableReader.TryGetRecordAt(moved.NewPosition) is { } movedRecord)
            Tree.Upsert(movedRecord.Key, moved.NewPosition);

        Tree.Upsert(key, insertResult.Position);
    }

    // Atualiza a árvore após uma remoção no arquivo de dados.
    public void ApplyDelete(TKey key)
        => Tree?.Remove(key);
}
