namespace ECommerceDatabase.MemoryIndexes;

// Árvore B+ em memória: os nodos internos guardam só chaves separadoras e ponteiros para os filhos,
// e as folhas guardam os pares (chave, posição do registro no arquivo de dados), encadeadas entre si.
// Convenção: Keys[i] de um nodo interno é a menor chave possível na subárvore Children[i + 1].
public sealed class BPlusTree<TKey> where TKey : IComparable<TKey>
{
    // Tamanho dos ponteiros/endereços considerados no cálculo da ordem (posição no arquivo ou filho).
    public const int PointerSize = sizeof(long);

    private Node _root;

    // Quantidade máxima de chaves por nodo (interno ou folha).
    public int MaxKeys { get; }
    // Quantidade mínima de chaves por nodo, exceto a raiz.
    public int MinKeys => MaxKeys / 2;
    public long Count { get; private set; }
    public int Height { get; private set; }

    public BPlusTree(int maxKeys)
    {
        if (maxKeys < 3)
            throw new ArgumentOutOfRangeException(nameof(maxKeys), "A árvore precisa de pelo menos 3 chaves por nodo.");

        MaxKeys = maxKeys;
        _root = new LeafNode(maxKeys);
        Height = 1;
    }

    // Define a ordem a partir do tamanho do bloco/página, para que cada nodo caiba em um bloco:
    // - nodo interno: n chaves + (n + 1) ponteiros  => n * keySize + (n + 1) * PointerSize <= blockSize
    // - folha: n pares (chave, posição) + ponteiro para a próxima folha => mesma conta.
    public static int CalculateMaxKeys(int blockSize, int keySize)
        => (blockSize - PointerSize) / (keySize + PointerSize);

    public static BPlusTree<TKey> FromBlockSize(int blockSize, int keySize)
        => new(CalculateMaxKeys(blockSize, keySize));

    public bool TryGetValue(TKey key, out long value)
    {
        var leaf = FindLeaf(key);
        var index = leaf.Keys.BinarySearch(key);

        if (index >= 0)
        {
            value = leaf.Values[index];
            return true;
        }

        value = default;
        return false;
    }

    // Insere a chave ou, se ela já existir, atualiza a posição associada.
    public void Upsert(TKey key, long value)
    {
        var split = Insert(_root, key, value);
        if (split == null)
            return;

        var newRoot = new InternalNode(MaxKeys);
        newRoot.Keys.Add(split.Value.Separator);
        newRoot.Children.Add(_root);
        newRoot.Children.Add(split.Value.Right);
        _root = newRoot;
        Height++;
    }

    public bool Remove(TKey key)
    {
        if (!Remove(_root, key))
            return false;

        // A raiz interna que ficou sem chaves é substituída pelo seu único filho.
        if (_root is InternalNode root && root.Keys.Count == 0)
        {
            _root = root.Children[0];
            Height--;
        }

        return true;
    }

    // Percorre as folhas em ordem, usando o encadeamento entre elas.
    public IEnumerable<(TKey Key, long Value)> EnumerateAll()
    {
        var node = _root;
        while (node is InternalNode internalNode)
            node = internalNode.Children[0];

        for (var leaf = (LeafNode?)node; leaf != null; leaf = leaf.Next)
            for (var i = 0; i < leaf.Keys.Count; i++)
                yield return (leaf.Keys[i], leaf.Values[i]);
    }

    public TreeStatistics GetStatistics()
    {
        long internalNodes = 0, leafNodes = 0, leafKeys = 0;
        var stack = new Stack<Node>();
        stack.Push(_root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is InternalNode internalNode)
            {
                internalNodes++;
                foreach (var child in internalNode.Children)
                    stack.Push(child);
            }
            else
            {
                leafNodes++;
                leafKeys += node.Keys.Count;
            }
        }

        var averageFill = leafNodes == 0 ? 0 : (double)leafKeys / (leafNodes * MaxKeys);
        return new TreeStatistics(MaxKeys, Height, Count, internalNodes, leafNodes, averageFill);
    }

    // Verifica as propriedades da árvore (ordem das chaves, ocupação mínima, folhas no mesmo nível). Usado em testes.
    public void Validate()
    {
        var leafDepths = new HashSet<int>();
        long count = 0;
        Validate(_root, default, false, default, false, 1, leafDepths, ref count);

        if (leafDepths.Count != 1 || leafDepths.First() != Height)
            throw new InvalidOperationException("As folhas não estão todas no mesmo nível.");
        if (count != Count)
            throw new InvalidOperationException("Quantidade de chaves inconsistente.");

        TKey? previous = default;
        var first = true;
        long linkedCount = 0;
        foreach (var (key, _) in EnumerateAll())
        {
            if (!first && previous!.CompareTo(key) >= 0)
                throw new InvalidOperationException("Encadeamento das folhas fora de ordem.");
            previous = key;
            first = false;
            linkedCount++;
        }

        if (linkedCount != Count)
            throw new InvalidOperationException("Encadeamento das folhas não alcança todas as chaves.");
    }

    private void Validate(Node node, TKey? lower, bool hasLower, TKey? upper, bool hasUpper, int depth, HashSet<int> leafDepths, ref long count)
    {
        if (node != _root && node.Keys.Count < MinKeys)
            throw new InvalidOperationException("Nodo com menos chaves que o mínimo.");
        if (node.Keys.Count > MaxKeys)
            throw new InvalidOperationException("Nodo com mais chaves que o máximo.");

        for (var i = 0; i < node.Keys.Count; i++)
        {
            var key = node.Keys[i];
            if (i > 0 && node.Keys[i - 1].CompareTo(key) >= 0)
                throw new InvalidOperationException("Chaves fora de ordem no nodo.");
            if (hasLower && key.CompareTo(lower!) < 0)
                throw new InvalidOperationException("Chave menor que o limite inferior.");
            if (hasUpper && key.CompareTo(upper!) >= 0)
                throw new InvalidOperationException("Chave maior que o limite superior.");
        }

        if (node is LeafNode)
        {
            leafDepths.Add(depth);
            count += node.Keys.Count;
            return;
        }

        var internalNode = (InternalNode)node;
        if (internalNode.Children.Count != internalNode.Keys.Count + 1)
            throw new InvalidOperationException("Quantidade de filhos inconsistente.");

        for (var i = 0; i < internalNode.Children.Count; i++)
        {
            var childHasLower = i > 0 || hasLower;
            var childLower = i > 0 ? internalNode.Keys[i - 1] : lower;
            var childHasUpper = i < internalNode.Keys.Count || hasUpper;
            var childUpper = i < internalNode.Keys.Count ? internalNode.Keys[i] : upper;
            Validate(internalNode.Children[i], childLower, childHasLower, childUpper, childHasUpper, depth + 1, leafDepths, ref count);
        }
    }

    private LeafNode FindLeaf(TKey key)
    {
        var node = _root;
        while (node is InternalNode internalNode)
            node = internalNode.Children[ChildIndex(internalNode, key)];

        return (LeafNode)node;
    }

    // Índice do filho que pode conter a chave: quantidade de separadores menores ou iguais a ela.
    private static int ChildIndex(InternalNode node, TKey key)
    {
        int first = 0, last = node.Keys.Count;
        while (first < last)
        {
            var middle = first + (last - first) / 2;
            if (node.Keys[middle].CompareTo(key) <= 0)
                first = middle + 1;
            else
                last = middle;
        }

        return first;
    }

    private Split? Insert(Node node, TKey key, long value)
    {
        if (node is LeafNode leaf)
            return InsertIntoLeaf(leaf, key, value);

        var internalNode = (InternalNode)node;
        var childIndex = ChildIndex(internalNode, key);
        var split = Insert(internalNode.Children[childIndex], key, value);
        if (split == null)
            return null;

        internalNode.Keys.Insert(childIndex, split.Value.Separator);
        internalNode.Children.Insert(childIndex + 1, split.Value.Right);

        if (internalNode.Keys.Count <= MaxKeys)
            return null;

        // A chave do meio sobe para o pai e não fica em nenhuma das metades.
        var middle = internalNode.Keys.Count / 2;
        var separator = internalNode.Keys[middle];
        var right = new InternalNode(MaxKeys);

        right.Keys.AddRange(internalNode.Keys.GetRange(middle + 1, internalNode.Keys.Count - middle - 1));
        right.Children.AddRange(internalNode.Children.GetRange(middle + 1, internalNode.Children.Count - middle - 1));
        internalNode.Keys.RemoveRange(middle, internalNode.Keys.Count - middle);
        internalNode.Children.RemoveRange(middle + 1, internalNode.Children.Count - middle - 1);

        return new Split(separator, right);
    }

    private Split? InsertIntoLeaf(LeafNode leaf, TKey key, long value)
    {
        var index = leaf.Keys.BinarySearch(key);
        if (index >= 0)
        {
            leaf.Values[index] = value;
            return null;
        }

        index = ~index;
        leaf.Keys.Insert(index, key);
        leaf.Values.Insert(index, value);
        Count++;

        if (leaf.Keys.Count <= MaxKeys)
            return null;

        // Na folha, a primeira chave da metade direita é copiada para o pai.
        var middle = leaf.Keys.Count / 2;
        var right = new LeafNode(MaxKeys);

        right.Keys.AddRange(leaf.Keys.GetRange(middle, leaf.Keys.Count - middle));
        right.Values.AddRange(leaf.Values.GetRange(middle, leaf.Values.Count - middle));
        leaf.Keys.RemoveRange(middle, leaf.Keys.Count - middle);
        leaf.Values.RemoveRange(middle, leaf.Values.Count - middle);

        right.Next = leaf.Next;
        leaf.Next = right;

        return new Split(right.Keys[0], right);
    }

    private bool Remove(Node node, TKey key)
    {
        if (node is LeafNode leaf)
        {
            var index = leaf.Keys.BinarySearch(key);
            if (index < 0)
                return false;

            leaf.Keys.RemoveAt(index);
            leaf.Values.RemoveAt(index);
            Count--;
            return true;
        }

        var internalNode = (InternalNode)node;
        var childIndex = ChildIndex(internalNode, key);
        var child = internalNode.Children[childIndex];

        if (!Remove(child, key))
            return false;

        if (child.Keys.Count < MinKeys)
            FixUnderflow(internalNode, childIndex);

        return true;
    }

    // O filho ficou com menos chaves que o mínimo: pega uma chave emprestada de um irmão ou se funde com ele.
    private void FixUnderflow(InternalNode parent, int childIndex)
    {
        var child = parent.Children[childIndex];
        var left = childIndex > 0 ? parent.Children[childIndex - 1] : null;
        var right = childIndex < parent.Children.Count - 1 ? parent.Children[childIndex + 1] : null;

        if (left != null && left.Keys.Count > MinKeys)
            BorrowFromLeft(parent, childIndex, child, left);
        else if (right != null && right.Keys.Count > MinKeys)
            BorrowFromRight(parent, childIndex, child, right);
        else if (left != null)
            Merge(parent, childIndex - 1, left, child);
        else
            Merge(parent, childIndex, child, right!);
    }

    private static void BorrowFromLeft(InternalNode parent, int childIndex, Node child, Node left)
    {
        var last = left.Keys.Count - 1;

        if (child is LeafNode childLeaf)
        {
            var leftLeaf = (LeafNode)left;
            childLeaf.Keys.Insert(0, leftLeaf.Keys[last]);
            childLeaf.Values.Insert(0, leftLeaf.Values[last]);
            leftLeaf.Keys.RemoveAt(last);
            leftLeaf.Values.RemoveAt(last);
            parent.Keys[childIndex - 1] = childLeaf.Keys[0];
            return;
        }

        var childInternal = (InternalNode)child;
        var leftInternal = (InternalNode)left;
        childInternal.Keys.Insert(0, parent.Keys[childIndex - 1]);
        childInternal.Children.Insert(0, leftInternal.Children[^1]);
        parent.Keys[childIndex - 1] = leftInternal.Keys[last];
        leftInternal.Keys.RemoveAt(last);
        leftInternal.Children.RemoveAt(leftInternal.Children.Count - 1);
    }

    private static void BorrowFromRight(InternalNode parent, int childIndex, Node child, Node right)
    {
        if (child is LeafNode childLeaf)
        {
            var rightLeaf = (LeafNode)right;
            childLeaf.Keys.Add(rightLeaf.Keys[0]);
            childLeaf.Values.Add(rightLeaf.Values[0]);
            rightLeaf.Keys.RemoveAt(0);
            rightLeaf.Values.RemoveAt(0);
            parent.Keys[childIndex] = rightLeaf.Keys[0];
            return;
        }

        var childInternal = (InternalNode)child;
        var rightInternal = (InternalNode)right;
        childInternal.Keys.Add(parent.Keys[childIndex]);
        childInternal.Children.Add(rightInternal.Children[0]);
        parent.Keys[childIndex] = rightInternal.Keys[0];
        rightInternal.Keys.RemoveAt(0);
        rightInternal.Children.RemoveAt(0);
    }

    // Junta o nodo da direita (Children[leftIndex + 1]) no da esquerda e remove o separador entre eles do pai.
    private static void Merge(InternalNode parent, int leftIndex, Node left, Node right)
    {
        if (left is LeafNode leftLeaf)
        {
            var rightLeaf = (LeafNode)right;
            leftLeaf.Keys.AddRange(rightLeaf.Keys);
            leftLeaf.Values.AddRange(rightLeaf.Values);
            leftLeaf.Next = rightLeaf.Next;
        }
        else
        {
            var leftInternal = (InternalNode)left;
            var rightInternal = (InternalNode)right;
            leftInternal.Keys.Add(parent.Keys[leftIndex]);
            leftInternal.Keys.AddRange(rightInternal.Keys);
            leftInternal.Children.AddRange(rightInternal.Children);
        }

        parent.Keys.RemoveAt(leftIndex);
        parent.Children.RemoveAt(leftIndex + 1);
    }

    private abstract class Node(int maxKeys)
    {
        // Capacidade + 1 para comportar o estouro temporário antes da divisão.
        public List<TKey> Keys { get; } = new(maxKeys + 1);
    }

    private sealed class InternalNode(int maxKeys) : Node(maxKeys)
    {
        public List<Node> Children { get; } = new(maxKeys + 2);
    }

    private sealed class LeafNode(int maxKeys) : Node(maxKeys)
    {
        public List<long> Values { get; } = new(maxKeys + 1);
        public LeafNode? Next { get; set; }
    }

    private readonly record struct Split(TKey Separator, Node Right);
}

public sealed record TreeStatistics(int MaxKeys, int Height, long Count, long InternalNodes, long LeafNodes, double AverageLeafFill);
