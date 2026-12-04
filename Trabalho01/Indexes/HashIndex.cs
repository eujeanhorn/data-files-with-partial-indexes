namespace ECommerceDatabase.Indexes;

// Índice em memória por tabela hash para uma coluna QUE NÃO É a chave de ordenação (portanto com valores repetidos).
// Mapeia: valor da coluna -> posições (em bytes) dos registros com esse valor no arquivo de dados.
//
// Resolução de colisões: ENCADEAMENTO SEPARADO (separate chaining).
//   - O vetor _buckets guarda, em cada posição, o início de uma lista encadeada de "entradas" (uma por valor distinto).
//     Valores distintos com o mesmo bucket formam essa cadeia de colisão.
//   - Cada entrada guarda o início de uma segunda lista, a dos registros que têm aquele valor (a "lista de posições").
//   - As listas são encadeadas por índices em vetores (e não por objetos), o que evita alocar um objeto por registro
//     e mantém o consumo de memória baixo para milhões de registros.
// Quando o fator de carga (valores distintos / buckets) passa de 0,75, o vetor de buckets dobra e as entradas são redistribuídas.
public sealed class HashIndex<TColumn> where TColumn : notnull
{
    private const double MaxLoadFactor = 0.75;
    private const int NoLink = -1;

    private readonly Func<TColumn, int> _hashFunction;
    private readonly IEqualityComparer<TColumn> _comparer;

    // Cadeias de colisão (uma entrada por valor distinto).
    private int[] _buckets;
    private TColumn[] _keys = new TColumn[16];
    private int[] _hashes = new int[16];
    private int[] _nextEntry = new int[16];
    private int[] _firstRecord = new int[16];
    private int _entriesUsed;
    private int _freeEntry = NoLink;
    private int _keyCount;

    // Listas de posições (um nó por registro indexado).
    private long[] _positions = new long[16];
    private int[] _nextRecord = new int[16];
    private int _recordsUsed;
    private int _freeRecord = NoLink;
    private int _recordCount;

    public int KeyCount => _keyCount;
    public int RecordCount => _recordCount;

    public HashIndex(Func<TColumn, int> hashFunction, IEqualityComparer<TColumn>? comparer = null, int initialBucketCount = 1 << 12)
    {
        if (initialBucketCount < 2 || (initialBucketCount & (initialBucketCount - 1)) != 0)
            throw new ArgumentException("A quantidade inicial de buckets deve ser uma potência de 2.", nameof(initialBucketCount));

        _hashFunction = hashFunction;
        _comparer = comparer ?? EqualityComparer<TColumn>.Default;
        _buckets = NewBuckets(initialBucketCount);
    }

    public void Clear()
    {
        _buckets = NewBuckets(1 << 12);
        _keys = new TColumn[16];
        _hashes = new int[16];
        _nextEntry = new int[16];
        _firstRecord = new int[16];
        _entriesUsed = 0;
        _freeEntry = NoLink;
        _keyCount = 0;

        _positions = new long[16];
        _nextRecord = new int[16];
        _recordsUsed = 0;
        _freeRecord = NoLink;
        _recordCount = 0;
    }

    // Indexa um registro: guarda a posição dele na lista do valor informado.
    public void Add(TColumn key, long position)
    {
        var hash = ComputeHash(key);
        var bucket = hash & (_buckets.Length - 1);
        var entry = FindEntry(key, hash, bucket, out _);

        if (entry == NoLink)
        {
            if (_keyCount + 1 > _buckets.Length * MaxLoadFactor)
            {
                Resize();
                bucket = hash & (_buckets.Length - 1);
            }

            entry = AllocateEntry();
            _keys[entry] = key;
            _hashes[entry] = hash;
            _firstRecord[entry] = NoLink;

            // Insere no início da cadeia de colisão do bucket.
            _nextEntry[entry] = _buckets[bucket];
            _buckets[bucket] = entry;
            _keyCount++;
        }

        var record = AllocateRecord();
        _positions[record] = position;
        _nextRecord[record] = _firstRecord[entry];
        _firstRecord[entry] = record;
        _recordCount++;
    }

    // Posições dos registros que têm exatamente esse valor (lista vazia se não houver).
    public List<long> Find(TColumn key)
    {
        var result = new List<long>();

        var hash = ComputeHash(key);
        var entry = FindEntry(key, hash, hash & (_buckets.Length - 1), out _);
        if (entry == NoLink)
            return result;

        for (var record = _firstRecord[entry]; record != NoLink; record = _nextRecord[record])
            result.Add(_positions[record]);

        return result;
    }

    // Remove um registro do índice (usado quando o registro é removido do arquivo).
    public bool Remove(TColumn key, long position)
    {
        var hash = ComputeHash(key);
        var bucket = hash & (_buckets.Length - 1);
        var entry = FindEntry(key, hash, bucket, out var previousEntry);
        if (entry == NoLink)
            return false;

        var previousRecord = NoLink;
        for (var record = _firstRecord[entry]; record != NoLink; previousRecord = record, record = _nextRecord[record])
        {
            if (_positions[record] != position)
                continue;

            var next = _nextRecord[record];
            if (previousRecord == NoLink)
                _firstRecord[entry] = next;
            else
                _nextRecord[previousRecord] = next;

            FreeRecord(record);
            _recordCount--;

            // Valor sem nenhum registro: sai da cadeia de colisão do bucket.
            if (_firstRecord[entry] == NoLink)
            {
                if (previousEntry == NoLink)
                    _buckets[bucket] = _nextEntry[entry];
                else
                    _nextEntry[previousEntry] = _nextEntry[entry];

                FreeEntry(entry);
                _keyCount--;
            }

            return true;
        }

        return false;
    }

    // Atualiza a posição de um registro (ocorre quando uma inserção move um registro de lugar no arquivo).
    public bool UpdatePosition(TColumn key, long oldPosition, long newPosition)
    {
        var hash = ComputeHash(key);
        var entry = FindEntry(key, hash, hash & (_buckets.Length - 1), out _);
        if (entry == NoLink)
            return false;

        for (var record = _firstRecord[entry]; record != NoLink; record = _nextRecord[record])
        {
            if (_positions[record] != oldPosition)
                continue;

            _positions[record] = newPosition;
            return true;
        }

        return false;
    }

    public HashIndexStats GetStats()
    {
        var usedBuckets = 0;
        var maxChain = 0;

        foreach (var head in _buckets)
        {
            if (head == NoLink)
                continue;

            usedBuckets++;

            var length = 0;
            for (var entry = head; entry != NoLink; entry = _nextEntry[entry])
                length++;

            maxChain = Math.Max(maxChain, length);
        }

        return new HashIndexStats(
            BucketCount: _buckets.Length,
            KeyCount: _keyCount,
            RecordCount: _recordCount,
            UsedBuckets: usedBuckets,
            CollidingKeys: _keyCount - usedBuckets,
            MaxChainLength: maxChain,
            AverageChainLength: usedBuckets == 0 ? 0 : (double)_keyCount / usedBuckets,
            LoadFactor: (double)_keyCount / _buckets.Length);
    }

    private int ComputeHash(TColumn key)
        => _hashFunction(key) & int.MaxValue;

    // Percorre a cadeia de colisão do bucket. Também devolve a entrada anterior na cadeia (para poder desligar a entrada).
    private int FindEntry(TColumn key, int hash, int bucket, out int previous)
    {
        previous = NoLink;

        for (var entry = _buckets[bucket]; entry != NoLink; entry = _nextEntry[entry])
        {
            if (_hashes[entry] == hash && _comparer.Equals(_keys[entry], key))
                return entry;

            previous = entry;
        }

        return NoLink;
    }

    private void Resize()
    {
        var newBuckets = NewBuckets(_buckets.Length * 2);

        for (var bucket = 0; bucket < _buckets.Length; bucket++)
        {
            var entry = _buckets[bucket];
            while (entry != NoLink)
            {
                var next = _nextEntry[entry];
                var newBucket = _hashes[entry] & (newBuckets.Length - 1);

                _nextEntry[entry] = newBuckets[newBucket];
                newBuckets[newBucket] = entry;

                entry = next;
            }
        }

        _buckets = newBuckets;
    }

    private int AllocateEntry()
    {
        if (_freeEntry != NoLink)
        {
            var reused = _freeEntry;
            _freeEntry = _nextEntry[reused];
            return reused;
        }

        if (_entriesUsed == _keys.Length)
        {
            var newSize = _keys.Length * 2;
            Array.Resize(ref _keys, newSize);
            Array.Resize(ref _hashes, newSize);
            Array.Resize(ref _nextEntry, newSize);
            Array.Resize(ref _firstRecord, newSize);
        }

        return _entriesUsed++;
    }

    private void FreeEntry(int entry)
    {
        _keys[entry] = default!;
        _nextEntry[entry] = _freeEntry;
        _freeEntry = entry;
    }

    private int AllocateRecord()
    {
        if (_freeRecord != NoLink)
        {
            var reused = _freeRecord;
            _freeRecord = _nextRecord[reused];
            return reused;
        }

        if (_recordsUsed == _positions.Length)
        {
            var newSize = _positions.Length * 2;
            Array.Resize(ref _positions, newSize);
            Array.Resize(ref _nextRecord, newSize);
        }

        return _recordsUsed++;
    }

    private void FreeRecord(int record)
    {
        _nextRecord[record] = _freeRecord;
        _freeRecord = record;
    }

    private static int[] NewBuckets(int size)
    {
        var buckets = new int[size];
        Array.Fill(buckets, NoLink);
        return buckets;
    }
}
