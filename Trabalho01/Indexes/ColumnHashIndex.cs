using ECommerceDatabase.Flags;
using ECommerceDatabase.TableReaders;
using ECommerceDatabase.TableReaders.Models;
using System.Diagnostics;

namespace ECommerceDatabase.Indexes;

public delegate bool TryParseValue<T>(string text, out T value);

// Visão do índice hash de uma coluna sem depender do tipo da coluna (int, long, string...),
// para que menus e experimentos funcionem igual para qualquer coluna e qualquer tabela.
public interface IColumnHashIndex<TRecord> where TRecord : class
{
    string ColumnName { get; }
    bool IsBuilt { get; }

    // (Re)cria o índice lendo o arquivo de dados inteiro. Retorna o tempo gasto.
    TimeSpan Build();
    void Invalidate();
    HashIndexStats GetStats();

    bool TryParseValue(string text, out object? value);
    object GetValue(TRecord record);

    // Pesquisa pelo índice hash: acha as posições na tabela hash e lê só esses registros do arquivo.
    List<TRecord> SearchByHash(object value);
    // Pesquisa exaustiva: lê o arquivo de dados inteiro comparando a coluna registro a registro.
    List<TRecord> SearchExhaustive(object value);

    // Mantêm o índice em dia quando o arquivo de dados é alterado (modificação incremental, sem recriar).
    void NotifyInserted(TRecord record, InsertResult result);
    void NotifyDeleted(RecordLocation<TRecord> deleted);
}

public sealed class ColumnHashIndex<TRecord, TKey, TColumn> : IColumnHashIndex<TRecord>
    where TRecord : class, ITableRecord<TKey>
    where TKey : IComparable<TKey>
    where TColumn : notnull
{
    private readonly TableReader<TRecord, TKey> _reader;
    private readonly Func<TRecord, TColumn> _columnSelector;
    private readonly TryParseValue<TColumn> _tryParse;
    private readonly HashIndex<TColumn> _index;
    private bool _isBuilt;

    public string ColumnName { get; }
    public bool IsBuilt => _isBuilt;

    public ColumnHashIndex(
        TableReader<TRecord, TKey> reader,
        string columnName,
        Func<TRecord, TColumn> columnSelector,
        Func<TColumn, int> hashFunction,
        TryParseValue<TColumn> tryParse)
    {
        _reader = reader;
        ColumnName = columnName;
        _columnSelector = columnSelector;
        _tryParse = tryParse;
        _index = new HashIndex<TColumn>(hashFunction);
    }

    public TimeSpan Build()
    {
        var start = Stopwatch.GetTimestamp();

        _index.Clear();
        foreach (var location in _reader.ScanPhysical())
            _index.Add(_columnSelector(location.Record), location.Position);

        _isBuilt = true;
        return Stopwatch.GetElapsedTime(start);
    }

    public void Invalidate()
    {
        _index.Clear();
        _isBuilt = false;
    }

    public HashIndexStats GetStats()
        => _index.GetStats();

    public bool TryParseValue(string text, out object? value)
    {
        if (_tryParse(text, out var parsed))
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    public object GetValue(TRecord record)
        => _columnSelector(record);

    public List<TRecord> SearchByHash(object value)
    {
        if (!_isBuilt)
            throw new InvalidOperationException("O índice hash ainda não foi criado.");

        var positions = _index.Find((TColumn)value);

        // Lê os registros em ordem crescente de posição: acessos mais próximos no arquivo.
        positions.Sort();

        var result = new List<TRecord>(positions.Count);
        foreach (var position in positions)
        {
            var record = _reader.ReadAt(position);
            if (!FlagsHelper.RecordIsDeleted(record))
                result.Add(record);
        }

        return result;
    }

    public List<TRecord> SearchExhaustive(object value)
    {
        var target = (TColumn)value;
        var comparer = EqualityComparer<TColumn>.Default;

        var result = new List<TRecord>();
        foreach (var location in _reader.ScanPhysical())
        {
            if (comparer.Equals(_columnSelector(location.Record), target))
                result.Add(location.Record);
        }

        return result;
    }

    public void NotifyInserted(TRecord record, InsertResult result)
    {
        if (!_isBuilt)
            return;

        // Se a inserção moveu um registro de lugar, a posição dele no índice precisa ser corrigida ANTES de
        // indexar o novo registro (o novo ocupa justamente a posição antiga do movido).
        if (result.Moved is { } moved)
        {
            var movedRecord = _reader.ReadAt(moved.NewPosition);
            _index.UpdatePosition(_columnSelector(movedRecord), moved.OldPosition, moved.NewPosition);
        }

        _index.Add(_columnSelector(record), result.Position);
    }

    public void NotifyDeleted(RecordLocation<TRecord> deleted)
    {
        if (!_isBuilt)
            return;

        _index.Remove(_columnSelector(deleted.Record), deleted.Position);
    }
}
