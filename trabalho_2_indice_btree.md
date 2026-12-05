# Trabalho II — Índice em memória: árvore B+ (Produtos)

Resultados extraídos do programa (menu **Produtos**, opções 5, 6, 9 e 11).

## Descrição do índice

- **Estrutura:** árvore B+ em memória sobre a chave de ordenação do arquivo de produtos (`product_id`).
- **Nodos internos** guardam só as chaves separadoras e os ponteiros para os filhos; as **folhas** guardam os pares (chave, posição do registro no arquivo `.bin`) e são encadeadas entre si.
- **Ordem da árvore:** definida a partir do tamanho do bloco/página, para que cada nodo caiba em um bloco:
  - chave (`int`) de 4 bytes e ponteiros/posições de 8 bytes;
  - `n × 4 + (n + 1) × 8 ≤ 4096`, o que dá **340 chaves por nodo** (mínimo de 170, exceto na raiz).
- **Inclusão:** se um nodo passa de 340 chaves, ele é dividido e uma chave sobe para o pai.
- **Remoção:** se um nodo fica com menos de 170 chaves, pega uma chave emprestada de um irmão ou se funde com ele.

## 1. Criação do índice

A criação leva **entre 120 e 200 ms** com o conjunto de dados usado. Os melhores tempos aparecem depois de algumas execuções da criação do índice, por causa do otimizador do runtime (JIT) e do funcionamento da alocação de memória em C#.

| Informação | Valor |
|---|---|
| Tamanho do bloco/página | 4096 bytes |
| Máximo de chaves por nodo | 340 (mínimo 170, exceto na raiz) |
| Chaves indexadas | 206.880 |
| Altura | 3 |
| Nodos internos | 8 |
| Folhas | 1.216 |
| Ocupação média das folhas | 50,0% |

A ocupação de 50% acontece porque o índice é criado inserindo as chaves em ordem crescente: cada divisão de folha deixa metade das chaves em cada lado, e as folhas da esquerda não recebem mais chaves.

## 2. Consultas: índice em arquivo x árvore B+

Cinco consultas pela chave de ordenação. Cada tempo é a média de várias execuções da mesma consulta, depois de uma execução de aquecimento que não entra na média.

| ID | Encontrado | Direto no arquivo | Índice parcial (arquivo) | Árvore B+ (busca) | Árvore B+ (busca + leitura) |
|---:|:---:|---:|---:|---:|---:|
| 1000365 | Sim | 0,0789 ms | 0,0274 ms | 0,0002 ms | 0,0015 ms |
| 13300675 | Sim | 0,0574 ms | 0,0289 ms | 0,0001 ms | 0,0014 ms |
| 26205025 | Sim | 0,0706 ms | 0,0433 ms | 0,0001 ms | 0,0013 ms |
| 100028559 | Sim | 0,0533 ms | 0,0389 ms | 0,0001 ms | 0,0014 ms |
| 100028560 | Não | 0,0535 ms | 0,0397 ms | 0,0001 ms | 0,0001 ms |
| **Média** | | **0,0627 ms** | **0,0356 ms** | **0,0001 ms** | **0,0011 ms** |

- **Direto no arquivo:** busca binária no arquivo de dados `.bin`.
- **Índice parcial:** busca binária no índice parcial (`.idx`) e leitura sequencial do arquivo de dados a partir da posição encontrada.
- **Árvore B+ (busca):** só a busca em memória da posição do registro.
- **Árvore B+ (busca + leitura):** busca em memória mais a leitura do registro no arquivo de dados. É a comparação justa com o índice parcial, que também devolve o registro.

Na média, a consulta pela árvore B+ com leitura do registro foi cerca de **32 vezes mais rápida** que o índice parcial e **57 vezes mais rápida** que a busca direta no arquivo. Para o ID inexistente, a árvore nem acessa o arquivo, por isso o tempo é igual ao da busca em memória.

## 3. Inclusão e remoção de registros

| Operação | Arquivo de dados | Modificação da árvore B+ | Recriação da árvore B+ |
|---|---:|---:|---:|
| Inclusão de um registro | 2,1116 ms | 0,5195 ms | 121,3051 ms |
| Remoção de um registro | 0,6732 ms | 0,6049 ms | 124,1860 ms |

Modificar a árvore (inserir ou remover só a chave afetada) custa menos de 1 ms, enquanto recriá-la do zero exige ler o arquivo de dados inteiro e leva cerca de 120 ms, ou seja, mais de **200 vezes** o tempo da modificação.
