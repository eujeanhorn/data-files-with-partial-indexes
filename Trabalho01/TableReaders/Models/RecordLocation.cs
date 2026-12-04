namespace ECommerceDatabase.TableReaders.Models;

// Um registro junto com a posição (em bytes) em que ele está no arquivo de dados.
public readonly record struct RecordLocation<TRecord>(TRecord Record, long Position);

// Registro que mudou de posição durante uma inserção (ocorre quando o novo registro vira o primeiro da tabela).
public readonly record struct MovedRecord(long OldPosition, long NewPosition);

// Resultado de uma inserção: onde o novo registro ficou e qual registro existente foi movido, se algum.
public readonly record struct InsertResult(long Position, MovedRecord? Moved);
