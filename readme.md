# Arquivos de dados com índices parciais

Programa de console em C# que guarda dados de um e-commerce (produtos e sessões de usuários) em **arquivos binários com registros de tamanho fixo**, ordenados pela chave, e permite pesquisar neles direto no arquivo ou usando um **índice parcial**.

## Requisitos

- [.NET SDK 10](https://dotnet.microsoft.com/download) (o projeto usa `net10.0`)
- Um CSV de eventos de e-commerce com as colunas:

  ```
  event_time,event_type,product_id,category_id,category_code,brand,price,user_id,user_session
  ```

## Configuração

Os caminhos dos arquivos de dados estão fixos em [Program.cs](Trabalho01/Program.cs). Antes de rodar, troque-os por caminhos válidos na sua máquina:

```csharp
using var productsTableReader = new ProductsTableReader("C:\\caminho\\products.bin");
using var userSessionTableReader = new UserSessionsTableReader("C:\\caminho\\user_sessions.bin");
```

Os arquivos `.bin` são criados automaticamente se não existirem. O índice parcial de cada tabela é salvo ao lado, com extensão `.idx`.

### Dados iniciais prontos

Se não quiser importar o CSV, baixe o [all_data.zip](https://drive.google.com/file/d/1s9bmy1WA5m5kd2fUQKH7moZmPPZ9-jOx/view). Ele traz um conjunto inicial de dados já gerado nos arquivos `products.bin` e `user_sessions.bin`. Extraia os dois na pasta configurada em `Program.cs` (por exemplo, `C:\caminho\`). Os índices `.idx` são gerados na primeira pesquisa por índice parcial.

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

O menu de **Produtos** tem ainda as opções do índice em memória:

| Opção | O que faz |
|---|---|
| 7 - Criar índice em memória (árvore B+) | Cria (ou recria) a árvore B+ e mostra o tempo de criação, a ordem e a altura |
| 8 - Pesquisa usando índice em memória (árvore B+) | Busca a posição na árvore e lê o registro no arquivo |
| 9 - Comparar consultas (índice parcial x árvore B+) | Executa 4 ou 5 consultas pelos três métodos e mostra uma tabela com os tempos médios |

As pesquisas, inclusões e remoções de produtos mostram o tempo que levaram. Com a árvore criada, a inclusão e a remoção também mostram o tempo de modificar a árvore e o tempo de recriá-la do zero.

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
