# Arquivos de dados com índices parciais

Programa de console em C# que guarda dados de um e-commerce (produtos e sessões de usuários) em **arquivos binários com registros de tamanho fixo**, ordenados pela chave, e permite pesquisar neles direto no arquivo ou usando um **índice parcial**.

## Requisitos

- [.NET SDK 10](https://dotnet.microsoft.com/download) (o projeto usa `net10.0`)
- Um CSV de eventos de e-commerce com as colunas:

  ```
  event_time,event_type,product_id,category_id,category_code,brand,price,user_id,user_session
  ```

## Configuração

Os caminhos dos arquivos de dados estão fixos em [Program.cs](Trabalho01/Program.cs) e são relativos à pasta de onde o programa é executado:

```csharp
const string productsFilePath = "data\\products.bin";
const string userSessionsFilePath = "data\\user_sessions.bin";
```

Se quiser usar outra pasta, troque esses caminhos. A pasta `data` e os arquivos `.bin` são criados automaticamente se não existirem. O índice parcial de cada tabela é salvo ao lado, com extensão `.idx`.

### Dados iniciais prontos

Se não quiser importar o CSV, baixe o [all_data.zip](https://drive.google.com/file/d/1s9bmy1WA5m5kd2fUQKH7moZmPPZ9-jOx/view). Ele traz um conjunto inicial de dados já gerado nos arquivos `products.bin` e `user_sessions.bin`. Extraia os dois na pasta configurada em `Program.cs` (por padrão, `data\` dentro da pasta de onde o programa é executado). Os índices `.idx` são gerados na primeira pesquisa por índice parcial.

## Compilar e rodar

Na raiz do repositório:

```bash
dotnet build Trabalho01.slnx
```

```bash
dotnet run --project Trabalho01/ECommerceDatabase.csproj
```

Também dá para abrir `Trabalho01.slnx` no Visual Studio e rodar com F5.

## Uso

O menu principal tem duas tabelas: **Produtos** e **Sessões dos usuários**. Cada uma oferece:

| Opção | O que faz |
|---|---|
| 1 - Inserir dados iniciais | Lê o CSV e substitui todo o conteúdo da tabela |
| 2 - Mostrar dados | Lista os registros paginados (10 por página) |
| 3 - Pesquisa direto no arquivo de dados | Busca binária no próprio arquivo `.bin` |
| 4 - Pesquisa usando índice parcial | Busca binária no `.idx` e leitura sequencial a partir dali |
| 5 - Inserir registro | Insere um novo registro mantendo a ordem da chave |
| 6 - Remover registro | Marca o registro como removido (remoção lógica) |
| 7 - Índices hash em memória (Trabalho II) | Cria e pesquisa índices hash sobre colunas que não são a chave |
| 8 - Experimentos de desempenho dos índices (Trabalho II) | Roda as medições de tempo e gera um relatório em Markdown |

O menu de **Produtos** tem ainda as opções do índice árvore B+:

| Opção | O que faz |
|---|---|
| 9 - Criar índice em memória (árvore B+) | Cria (ou recria) a árvore B+ e mostra o tempo de criação, a ordem e a altura |
| 10 - Pesquisa usando índice em memória (árvore B+) | Busca a posição na árvore e lê o registro no arquivo |
| 11 - Comparar consultas (índice parcial x árvore B+) | Executa 4 ou 5 consultas pelos três métodos e mostra uma tabela com os tempos médios |

As pesquisas, inclusões e remoções de produtos mostram o tempo que levaram. Na inclusão e na remoção, os índices em memória já criados (hash e árvore B+) são atualizados e o tempo de cada atualização é mostrado; para a árvore B+ também é mostrado o tempo de recriá-la do zero. Os resultados medidos estão em [trabalho_2_indice_btree.md](trabalho_2_indice_btree.md).

Na importação:

- **Produtos**: cada produto aparece em vários eventos; fica só a primeira ocorrência, e os produtos são ordenados por `product_id`.
- **Sessões**: o CSV **precisa já estar ordenado por `user_session`**; linhas sem sessão são ignoradas.

## Como funciona

### Arquivo de dados (`.bin`)

Cada tabela é um arquivo com registros de tamanho fixo, gravados em binário e ordenados pela chave:

- **Produto** (chave `product_id`, 100 bytes): id, id da categoria, código da categoria (38), marca (32), preço.
- **Sessão** (chave `user_session`, 70 bytes): id da sessão (36), id do usuário, id do produto, tipo do evento (8), data/hora.

Todo registro termina com três campos de controle:

- **flags** (1 byte): indica se o registro foi removido ou se é um registro de extensão;
- **continuation** (8 bytes): posição do próximo registro na ordem da chave (`0` = o próximo é o registro seguinte no arquivo);
- **`\n`** (1 byte), só para facilitar a visualização do arquivo.

O arquivo é dividido em duas áreas:

1. **Área principal**: os registros importados, em ordem e contíguos.
2. **Área de extensão**: registros inseridos depois, sempre gravados no fim do arquivo.

Uma inserção não move os registros existentes: o novo registro vai para o fim do arquivo e é "encadeado" ajustando o `continuation` do registro anterior a ele. Assim, percorrer a tabela seguindo os `continuation` sempre retorna os registros em ordem.

A remoção é lógica: só liga a flag de removido, e o registro passa a ser ignorado nas listagens e pesquisas.

### Pesquisa direto no arquivo

Faz uma busca binária na área principal para achar o último registro com chave menor que a procurada e, a partir dele, segue a cadeia de `continuation` até encontrar a chave (ou passar dela).

### Pesquisa com índice parcial (`.idx`)

O índice guarda a chave e a posição de **um a cada N registros** da área principal (N = 50 para produtos, 1000 para sessões). A busca binária é feita no índice, que fica em memória, e depois o arquivo de dados é lido a partir da posição encontrada, assim como na pesquisa direta.

Como inserções não alteram a área principal, o índice só é reconstruído quando o tamanho dela muda (por exemplo, após uma nova importação).

### Índice em memória: árvore B+ (produtos)

Índice sobre a chave de ordenação (`product_id`), mantido só em memória:

- **Nodos internos** guardam apenas chaves separadoras e ponteiros para os filhos.
- **Folhas** guardam os pares (chave, posição do registro no `.bin`) e são encadeadas entre si.
- **Ordem**: definida pelo tamanho do bloco/página (4096 bytes), para que um nodo caiba em um bloco. Com chave de 4 bytes e ponteiros/posições de 8 bytes: `n * 4 + (n + 1) * 8 <= 4096`, ou seja, **340 chaves por nodo** (mínimo de 170, exceto na raiz). A folha dá a mesma conta: 340 pares de 12 bytes mais o ponteiro para a próxima folha.
- **Criação**: o arquivo de dados é percorrido na ordem da chave e cada (chave, posição) é inserido na árvore.
- **Inclusão**: insere a chave na folha; se a folha passar de 340 chaves, ela é dividida e a primeira chave da metade direita sobe para o pai (divisões podem subir até a raiz).
- **Remoção**: remove a chave da folha; se o nodo ficar abaixo do mínimo, pega uma chave emprestada de um irmão ou se funde com ele.

## Estrutura do projeto

- `TableReaders/` — classe base `TableReader` com toda a lógica de leitura, gravação, busca e índice.
- `Products/` e `UserSessions/` — modelo, serialização, menu e formulários de cada tabela.
- `MemoryIndexes/` — árvore B+ (`BPlusTree`) e o índice em memória sobre uma tabela (`TreeIndex`).
- `Timing/` — medição dos tempos de execução.
- `Imports/` — leitura do CSV de eventos.
- `Menus/`, `Forms/`, `TeableViewers/`, `Consoles/` — utilitários da interface de console.

## Trabalho II: índices em memória

### Índice hash (`Indexes/`)

Índice em memória por **tabela hash** sobre uma coluna que **não é a chave de ordenação** (portanto com valores repetidos). Ele mapeia *valor da coluna → posições dos registros no arquivo de dados*.

| Tabela | Colunas que podem ganhar índice hash |
|---|---|
| Produtos (chave `product_id`) | Marca, ID da categoria, Código da categoria |
| Sessões (chave `user_session`) | ID do usuário, ID do produto |

**Resolução de colisões: encadeamento separado.** Cada posição do vetor de buckets guarda o início de uma lista encadeada de entradas; valores distintos que caem no mesmo bucket ficam nessa lista. Cada entrada, por sua vez, guarda a lista das posições dos registros com aquele valor. As listas são encadeadas por índices em vetores (sem um objeto por registro). Quando o fator de carga (valores distintos / buckets) passa de 0,75, o vetor de buckets dobra e as entradas são redistribuídas.

**Função de hash:** FNV-1a para texto e finalizador do MurmurHash3 para inteiros, ambos terminando com mistura de bits, porque o bucket é escolhido pelos bits de baixa ordem (tamanho potência de 2).

**Manutenção:** inserir e remover registros pelo menu atualiza os índices já criados (modificação incremental). Uma inserção que vira o primeiro registro da tabela move o antigo primeiro para o fim do arquivo, e o índice corrige a posição dele. Reimportar os dados iniciais invalida os índices (é preciso recriá-los).

### Experimentos (`Benchmarks/`)

A opção 8 de cada tabela pede a coluna do índice hash e gera o relatório `resultados_<tabela>_<data>.md` ao lado do arquivo de dados, com:

1. **Tempo de criação** do índice parcial (arquivo `.idx`) e do índice hash.
2. **Consultas pela chave de ordenação:** busca binária direta x índice parcial (5 chaves sorteadas, média de 20 execuções).
3. **Consultas pela coluna do hash:** busca exaustiva no arquivo x índice hash (5 valores sorteados).
4. **Inclusão e remoção** de 100 registros: modificar o índice hash x recriá-lo, com verificação de consistência.

As consultas usam semente fixa (as mesmas a cada execução). Inclusões e remoções são feitas numa **cópia temporária** do arquivo, então os dados originais não são alterados.
