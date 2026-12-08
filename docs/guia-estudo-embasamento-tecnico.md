# Guia de Estudo e Embasamento Técnico — Plataforma de Estoque Escasso

- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Objetivo deste documento:** Explicar de forma didática, profunda e ligada diretamente ao código do nosso projeto **como** e **por que** cada padrão arquitetural foi aplicado, servindo como material de estudo para responder qualquer pergunta técnica durante a apresentação.

---

## 1. Síncrono vs. Assíncrono: Onde e Por Que Usamos Cada Um?

Uma pergunta muito comum de professores é: *"Vocês transformaram tudo em assíncrono ou ainda existe parte síncrona? Em que situação vale a pena cada um?"*

### 1.1. Onde o sistema CONTINUA Síncrono (e por quê)
1. **Consulta de Catálogo (`GET /api/catalog`) e Consulta de Status (`GET /api/orders/{id}`):**
   - **Por que é síncrono?** Porque quem está abrindo a vitrine ou consultando o status precisa da resposta imediatamente na tela, e é apenas uma leitura rápida no PostgreSQL (leva menos de `5 ms`, sem chamar serviços externos lentos).
2. **A Gravação Inicial do Pedido na Entrada (`POST /api/checkout/async`):**
   - **Por que esse pedacinho inicial é síncrono?** Antes de responder `202 Accepted` para o cliente, a `Store.API` valida o JSON e grava o pedido (`Created`) + a mensagem do Outbox no PostgreSQL de forma síncrona (leva ~`2 ms` a `10 ms`). Só depois que está salvo no disco do banco é que respondemos `202 Accepted`. Se respondêssemos antes de salvar no banco e o servidor desligasse da tomada, o pedido do cliente sumiria.
3. **O Endpoint do Marco 1 (`POST /api/checkout/sync`):**
   - **Por que foi mantido?** Para fins de **comparação científica (`OE1`)**. Ele executa reserva + chamada ao gateway de pagamento (`150 ms`) + confirmação dentro da mesma requisição HTTP, provando por que o modelo 100% síncrono engargala sob pico de 2.000 compradores (`p95 = 5,49s`).

### 1.2. Onde o sistema VIROU Assíncrono no Marco 2 (e por quê)
1. **A Disputa de Reserva do Estoque e a Cobrança no Gateway de Pagamento (`150 ms`):**
   - **Por que virou assíncrono?** Porque o `PaymentGateway.API` é um sistema externo que demora `150 ms` para autorizar o cartão.
   - Na arquitetura síncrona (Marco 1), quando 2.000 pessoas clicam juntas, as threads do servidor ficam paradas esperando esses `150 ms` de rede externa (*Head-of-Line Blocking*).
   - No Marco 2 (`POST /api/checkout/async`), a API apenas registra a intenção de compra no banco e devolve `202 Accepted` em `~140 ms` a `275 ms`. O trabalho pesado (reservar estoque na fila e cobrar o cartão no gateway) acontece em segundo plano, e o front-end Next.js consulta `GET /api/orders/{id}` a cada `150 ms` até aparecer `Confirmed` ou `RejectedOutOfStock`.

> **Resumo de ouro para falar na apresentação:**
> *"Usamos **síncrono** para leituras rápidas e para registrar a intenção de compra no banco local. Usamos **assíncrono** sempre que há alta contenção sobre o mesmo recurso ou dependência de rede externa lenta (como o Gateway de Pagamentos de 150ms), evitando que a lentidão externa trave a porta de entrada da API."*

---

## 2. Como Evitamos Vender Mais do que Existe no Estoque? (Reserva Atômica SQL — `RN01` e `RN03`)

### O erro clássico que NÃO cometemos (*Read-Modify-Write*)
Se fizéssemos no código C#:
1. `SELECT stock_quantity FROM products WHERE id = @Id` (lê `1` unidade);
2. `if (stock > 0)` no C#;
3. `UPDATE products SET stock_quantity = 0`.

Quando **200 requisições** chegam no mesmo milissegundo, dezenas delas fariam o `SELECT` ao mesmo tempo, todas leriam `stock = 1`, todas passariam pelo `if` e venderíamos 50 vezes o mesmo pacote de café (*Overselling*).

### Como nós fizemos (`ProductRepository.cs`)
Mandamos uma **única instrução SQL condicional atômica** para o PostgreSQL:

```sql
UPDATE products
SET stock_quantity = stock_quantity - 1,
    updated_at = NOW()
WHERE id = @ProductId
  AND stock_quantity >= 1;
```

**Por que isso é à prova de balas?**
1. O próprio PostgreSQL coloca um *Row-Level Lock* (trava na linha do produto) durante o `UPDATE`.
2. Ele avalia `AND stock_quantity >= 1` e decrementa `stock_quantity - 1` na **mesma operação indivisível**.
3. Quando a unidade nº 500 é descontada, o estoque vira `0`. Para o comprador nº 501, a cláusula `WHERE ... AND stock_quantity >= 1` não encontra nenhuma linha (`affectedRows == 0`), e sabemos na hora que o estoque acabou!
4. Além disso, a tabela `products` tem uma trava física no banco: `CONSTRAINT chk_products_stock_non_negative CHECK (stock_quantity >= 0)` (`init.sql`). Mesmo que alguém errasse no código, o PostgreSQL jamais permitiria estoque `-1`.

---

## 3. Como Foi Aplicado o Padrão Transactional Outbox? (`OE2` e `RNF07`)

### 3.1. Qual problema ele resolve? (O Problema do *Dual-Write*)
Imagine o seguinte fluxo ingênuo no checkout assíncrono:
1. A API faz `INSERT INTO orders` no PostgreSQL (salvou o pedido!).
2. Na linha seguinte do código C#, a API tenta dar `Publish()` no RabbitMQ... **mas o RabbitMQ piscou ou a rede deu timeout de 1 segundo!**

**O que aconteceria sem o Outbox?**
O pedido ficaria salvo no PostgreSQL com status `Created` para sempre, mas a mensagem **nunca chegaria na fila** do RabbitMQ. O cliente ficaria esperando eternamente e o pedido ficaria "fantasma".
Tentar fazer o contrário (publicar no RabbitMQ primeiro e salvar no banco depois) é ainda pior: o consumidor da fila tentaria ler o pedido no banco antes do `INSERT` terminar!

### 3.2. Como aplicamos o Transactional Outbox na prática?
Dividimos em duas partes que trabalham juntas:

#### Parte A — Gravação Atômica na Mesma Transação (`OrderRepository.cs`)
Quando o cliente chama `POST /api/checkout/async`, nós **não** falamos com o RabbitMQ! Em vez disso, executamos uma única instrução SQL com CTE (*Common Table Expression*) no PostgreSQL que insere ao mesmo tempo:
1. O pedido na tabela `orders`;
2. O evento `OrderSubmittedEvent` (em JSON) na tabela `outbox_messages` (com `processed_at = NULL`);
3. A chave de idempotência na tabela `idempotency_keys`.

Como tudo está no **mesmo banco PostgreSQL e na mesma transação**, ou grava os três juntos (`COMMIT`), ou não grava nenhum (`ROLLBACK`). É fisicamente impossível existir um pedido sem a respectiva mensagem na tabela `outbox_messages`.

#### Parte B — O Worker Publicador em Segundo Plano (`OutboxPublisherWorker.cs`)
Temos um serviço em background (`BackgroundService` do .NET) rodando continuamente:
1. Ele busca no banco lotes de até 500 mensagens onde `processed_at IS NULL` usando `FOR UPDATE SKIP LOCKED` (para que, se houver mais de uma instância, uma não atropele a outra).
2. Ele publica cada mensagem no **RabbitMQ**.
3. Só depois que o RabbitMQ recebe a mensagem com sucesso, o worker roda `UPDATE outbox_messages SET processed_at = NOW() WHERE id = ANY(@Ids)`.
4. Se o RabbitMQ estiver fora do ar, o `processed_at` continua `NULL` e o worker tenta de novo automaticamente no próximo ciclo, garantindo **zero perda de mensagens (`RNF07`)**.

---

## 4. Como Funciona a Fila Particionada por Produto no RabbitMQ? (`OE1`)

### 4.1. Por que não usar uma fila única comum com 20 consumidores?
Se criássemos apenas 1 fila `store.orders` e colocássemos 20 consumidores lendo ao mesmo tempo:
- Os 20 consumidores pegariam 20 pedidos do **mesmo café** e tentariam dar `UPDATE products WHERE id = @ProductId` no PostgreSQL no mesmo milissegundo.
- Os 20 ficariam brigando pelo mesmo *lock* daquela linha no banco de dados.

### 4.2. Como nossa Fila Particionada resolve isso (`PartitionedEventBus.cs`)
1. Criamos **4 filas independentes (partições)** no RabbitMQ:
   - `store.orders.reservation.p0`
   - `store.orders.reservation.p1`
   - `store.orders.reservation.p2`
   - `store.orders.reservation.p3`
2. Cada fila é configurada no RabbitMQ com o argumento **`x-single-active-consumer = true`**, o que garante que apenas **1 consumidor ativo** processe aquela partição por vez, em ordem estrita (FIFO).
3. Como decidimos para qual partição vai cada pedido? Calculamos um hash matemático determinístico (**FNV-1a**) sobre o `ProductId`:
   $$\text{Partição} = \text{HashFNV1a}(\text{ProductId}) \bmod 4$$
   - Isso garante que **todos os pedidos do Produto A caem sempre na mesma partição** (processados em fila indiana sem briga de lock no banco!), enquanto pedidos do Produto B caem em outra partição e rodam em paralelo!

### 4.3. O Segredo da Seção 6.2: Reserva Serializada + Pagamento em Paralelo (`StockReservationProcessor.cs`)
Se o consumidor da partição ficasse parado `150 ms` esperando o `PaymentGateway.API` para cada um dos 500 pedidos, levaria $500 \times 150\text{ ms} = 75\text{ segundos}$ para esvaziar a fila!
Como resolvemos isso?
- **Passo 1 (Serializado na partição — demora ~1ms):** O consumidor da partição verifica o estoque e faz o decremento no PostgreSQL (`Created` $\rightarrow$ `StockReserved`).
- **Passo 2 (Em paralelo controlado — demora 150ms):** Assim que a unidade está reservada no banco, o consumidor dispara a cobrança HTTP de `150 ms` para o `PaymentGateway.API` em background (limitado por um `SemaphoreSlim(64)` para não afogar o gateway) e **já puxa imediatamente o próximo pedido da fila!**
- Quando o estoque chega a `0` no pedido nº 500, os outros 1.500 pedidos que estavam na fila são rejeitados em lote (`RejectedOutOfStock`) em poucos milissegundos, sem nunca chamar o gateway de pagamento!

---

## 5. Como Foi Aplicada a Idempotência de Ponta a Ponta? (`RN05`, `RN07`, `RNF06`)

### O que é Idempotência?
É a propriedade que garante que **executar a mesma operação 1 vez ou 10 vezes produz exatamente o mesmo resultado de 1 única execução**, sem efeitos colaterais duplicados (sem cobrar duas vezes ou descontar 2 cafés do estoque para o mesmo clique).

Nós aplicamos idempotência em **3 camadas independentes**:

### Barreira 1: Idempotência na Porta de Entrada HTTP (`RN07`)
- **Situação real:** O cliente clica no botão "Finalizar Compra", a internet do celular dele oscila e o navegador (ou o app) envia **duas requisições `POST /api/checkout/async` idênticas**.
- **Como funciona no código (`CheckoutEndpoints.cs` + `OrderRepository.cs`):**
  - O front-end gera um identificador único para aquela tentativa de compra e envia no header `Idempotency-Key`.
  - Na CTE SQL de criação do pedido, fazemos `INSERT INTO idempotency_keys (key, order_id, ...) ON CONFLICT (key) DO NOTHING`.
  - Se a chave já existir no banco, o PostgreSQL **não cria um segundo pedido** nem uma segunda mensagem no Outbox: ele apenas retorna o `orderId` original que já havia sido criado na primeira requisição, junto com o header `X-Idempotent-Replay: true`!

### Barreira 2: Idempotência no Consumidor da Fila (`RNF06`)
- **Situação real:** O `OutboxPublisherWorker` ou o RabbitMQ trabalha no modelo *At-Least-Once* (Entrega Pelo Menos Uma Vez). Se o consumidor processar a mensagem mas a conexão cair um milésimo de segundo antes de devolver o `ACK` ao RabbitMQ, o RabbitMQ vai entregar **a mesma mensagem de novo**.
- **Como funciona no código (`StockReservationProcessor.cs`):**
  - Antes de descontar 1 unidade do estoque, o consumidor executa:
    ```sql
    INSERT INTO processed_messages (message_id, consumer_name, order_id, aggregate_version, processed_at)
    VALUES (@MessageId, 'StockReservationConsumer', @OrderId, @AggregateVersion, NOW())
    ON CONFLICT (message_id, consumer_name) DO NOTHING;
    ```
  - Se `affectedRows == 0`, significa que aquele `MessageId` já foi processado antes! O consumidor simplesmente ignora a mensagem duplicada e dá `ACK` na fila sem mexer no estoque.

### Barreira 3: Controle de Versão do Agregado (`RN05`)
- **Situação real:** Um evento antigo referente à versão `v1` (`Created`) do pedido chega atrasado quando o pedido no banco já está na versão `v4` (`Confirmed` ou `ReservationReleased`).
- **Como funciona no código (`Order.cs`):**
  - Todo pedido nasce com `Version = 1`.
  - Cada mudança de estado soma `+1` na versão (`StockReserved = v2`, `PaymentApproved = v3`, `Confirmed = v4`).
  - O método `order.IsEventVersionStale(evt.AggregateVersion)` verifica se a versão do evento é menor que a versão atual do pedido no banco. Se for menor, o evento é descartado na hora.

---

## 6. Como Funciona a Compensação por Falha de Pagamento? (`RN06`)

- **Situação real:** O comprador nº 10 conseguiu reservar a unidade dele (`stock_quantity` caiu de `500` para `499`, e o pedido foi para `StockReserved`). Porém, quando chamamos o `PaymentGateway.API` (`150 ms` depois), o cartão dele não tinha limite e foi **recusado** (`Approved = false`).
- **Por que não dá para usar um simples `ROLLBACK` de banco de dados?**
  - Porque no modelo assíncrono (e mesmo no modelo orientado a estados), a transação que reservou o estoque (`StockReserved`) **já foi comitada** no banco antes de chamarmos a API externa de pagamento (nunca se deve segurar uma transação aberta no banco de dados enquanto se faz uma chamada HTTP externa!).
- **Como resolvemos (Transação Compensatória / Padrão Saga):**
  - Quando o gateway nega o pagamento (ou dá erro), o `StockReservationProcessor.cs` executa uma **ação compensatória explícita**:
    1. Marca o pedido como `PaymentFailed` (`v3`) e em seguida `ReservationReleased` (`v4`);
    2. Executa `UPDATE products SET stock_quantity = stock_quantity + 1 WHERE id = @ProductId`, devolvendo a unidade ao estoque para que outro comprador possa comprá-la!

---

## 7. Resumo Rápido das Perguntas Clássicas de Arguição ("Cola de Estudo")

1. **"Por que vocês não deixaram a transação do PostgreSQL aberta enquanto chamavam o Gateway de Pagamento?"**
   - **Resposta:** Porque uma chamada HTTP externa leva `150 ms` (ou até segundos se a rede oscilar). Segurar um *lock* transacional no PostgreSQL durante uma chamada HTTP externa esgota o pool de conexões do banco em poucos segundos e trava todas as outras consultas. Por isso comitamos a reserva (`StockReserved`) rapidamente (~`1 ms`), fazemos o pagamento fora da transação do banco e, se o pagamento falhar, aplicamos uma **transação compensatória** (`ReleaseStockAsync` — `RN06`).

2. **"Qual a diferença entre o erro `409/422 OutOfStock` do Marco 1 e o `202 Accepted` do Marco 2?"**
   - **Resposta:** No Marco 1 (síncrono), o cliente fica pendurado na chamada HTTP até o fim e já recebe `200 OK` (comprou) ou `422 OutOfStock` (acabou), mas isso custa `5,49 segundos` de espera no `p95`. No Marco 2 (assíncrono), se o estoque ainda não zerou na leitura rápida inicial, a API recebe o pedido em `~140 ms` com `202 Accepted` (dizendo *"recebi seu pedido e coloquei na fila"*), e o cliente descobre o resultado final (`Confirmed` ou `RejectedOutOfStock`) consultando `GET /api/orders/{id}` logo em seguida.

3. **"E se o estoque já estiver em `0` quando o comprador nº 1.800 mandar o request no Marco 2? Ele ainda entra na fila à toa?"**
   - **Resposta:** Não! Implementamos um *Fast-Reject* em `CheckoutEndpoints.cs`: quando o consumidor da fila percebe que a última unidade acabou de ser vendida, ele invalida o cache e se `product.StockQuantity <= 0`, a própria API já pode rejeitar imediatamente ou o consumidor rejeita em lote todos os pedidos `Created` restantes no banco com uma única query SQL (`RejectRemainingCreatedOrdersWhenDepletedAsync`), economizando fila e rede!
