namespace ECommerceDatabase.Indexes;

// Métricas da tabela hash, úteis para analisar a qualidade da função de hash e das colisões.
public readonly record struct HashIndexStats(
    int BucketCount,          // tamanho do vetor de buckets
    int KeyCount,             // valores distintos da coluna indexada
    int RecordCount,          // registros indexados (posições guardadas)
    int UsedBuckets,          // buckets com pelo menos uma chave
    int CollidingKeys,        // chaves distintas que caíram num bucket já ocupado (KeyCount - UsedBuckets)
    int MaxChainLength,       // maior cadeia de colisão (em chaves distintas)
    double AverageChainLength,// média de chaves por bucket ocupado
    double LoadFactor)        // KeyCount / BucketCount
{
    public override string ToString()
        => $"buckets={BucketCount:N0}, chaves distintas={KeyCount:N0}, registros={RecordCount:N0}, " +
           $"buckets usados={UsedBuckets:N0}, chaves em colisão={CollidingKeys:N0}, " +
           $"maior cadeia={MaxChainLength}, cadeia média={AverageChainLength:F2}, fator de carga={LoadFactor:F2}";
}
