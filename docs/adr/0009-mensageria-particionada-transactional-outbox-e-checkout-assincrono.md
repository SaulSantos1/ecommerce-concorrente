# ADR 0009 — Mensageria Particionada por Produto, Transactional Outbox e Checkout Assíncrono (Fatia 3)

- **Status:** Aceito
- **Data:** 2026-11-09
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 3 (Semanas 6 e 7) — Introdução de mensageria assíncrona com RabbitMQ, padrão de Tabela de Saída Transacional (*Transactional Outbox* — `OE2`, `RNF07`) e serialização de reservas por partição de produto (`OE1`, `RF02`, `RNF01`).

---

## 1. Contexto e Problema

A medição empírica do **Marco 1** (ADR 0008) sobre a arquitetura síncrona demonstrou que, embora a instrução condicional no PostgreSQL (`UPDATE products SET stock_quantity = stock_quantity - 1 WHERE id = @ProductId AND stock_quantity > 0`) preserve 100% da invariante de estoque (`RN01`), ela mantém a conexão HTTP do comprador bloqueada aguardando:
1. A resolução da disputa de *row-level lock* no banco relacional; e
2. O tempo de resposta síncrono do gateway externo de pagamento (`150 ms` no simulador, segundos em produção).

Sob 2.000 compradores simultâneos disputando 500 unidades, isso elevou a latência no percentil 95 (`p95`) para **`5,49 segundos`**, violando em mais de $18\times$ o requisito não funcional **`RNF01`** (`p95 <= 300 ms` e `p99 <= 800 ms`). Além disso, uma falha de rede entre a persistência do pedido e a publicação direta em uma fila causaria perda de eventos, violando **`RNF07`**.

---

## 2. Decisões Arquiteturais Adotadas

### 2.1. Padrão *Transactional Outbox* (`outbox_messages` + `OutboxPublisherWorker`)
1. Na recepção do checkout assíncrono (`POST /api/checkout/async` ou `POST /api/checkout` com `X-Checkout-Mode: async`), a `Store.API` abre uma única transação local no PostgreSQL (`OrderRepository.CreateWithOutboxAsync`) que insere:
   - O registro do pedido em `orders` com `status = 'Created'` e `version = 1`;
   - O evento `OrderSubmittedEvent` serializado na tabela `outbox_messages` (`processed_at = NULL`); e
   - O registro da `Idempotency-Key` em `idempotency_keys` (quando fornecida).
2. A requisição HTTP responde imediatamente com **`202 Accepted`** e a URL de acompanhamento `/api/orders/{orderId}` sem aguardar o broker de mensagens nem o gateway de pagamentos.
3. O serviço de segundo plano `OutboxPublisherWorker` é acordado instantaneamente por sinalização em memória (`NotifyNewMessages()`) — com varredura periódica de contingência a cada `50 ms` sobre o índice parcial `idx_outbox_unprocessed` — publica o evento no barramento particionado e marca `processed_at = NOW()`. Isso garante **perda zero de eventos (`RNF07`)**.

### 2.2. Serialização de Reserva por Partição (`PartitionedEventBus` — `OE1`)
1. O `PartitionedEventBus` calcula uma partição determinística `0..3` a partir do `ProductId` usando o algoritmo de hash FNV-1a sobre os 16 bytes do `Guid`.
2. No RabbitMQ, a exchange `store.orders.partitioned` roteia cada evento pela chave `partition.{0..3}` para quatro filas dedicadas (`store.orders.reservation.p0` .. `p3`), cada uma configurada com:
   - `x-single-active-consumer = true` (exclusividade de consumo por partição com promoção automática em caso de falha);
   - `prefetchCount = 1`.
3. Dessa forma, **todas as solicitações de reserva para um mesmo `ProductId` são processadas estritamente em série pela mesma partição**, eliminando a tempestade de contenção concorrente no banco de dados.

### 2.3. Separação entre Reserva Serializada e Cobrança Externa (Prevenção de *Head-of-Line Blocking*)
Conforme especificado na Seção 6.2 da proposta (*"Confirmada a reserva, o serviço de pagamentos inicia a cobrança junto ao gateway"*):
- O consumidor da partição (`StockReservationProcessor`) executa de forma serializada **apenas a validação de idempotência, versão do agregado (`RN05`) e reserva de estoque (`Created` $\rightarrow$ `StockReserved` ou `RejectedOutOfStock`)**.
- Uma vez garantida a reserva (`StockReserved`), a chamada HTTP de `150 ms` ao `PaymentGateway.API` é despachada com concorrência controlada (`SemaphoreSlim`), liberando imediatamente a partição do produto para reservar a unidade do próximo comprador da fila.

---

## 3. Alternativas Consideradas

| Alternativa | Prós | Contras | Decisão |
| :--- | :--- | :--- | :--- |
| **A. Publicar no RabbitMQ diretamente no endpoint HTTP após o `INSERT` no banco (Dual Write)** | Implementação mais simples (sem tabela `outbox_messages`). | Se o RabbitMQ oscilar ou o processo cair após o `COMMIT` no banco, o pedido fica órfão em `Created` para sempre, violando `OE2` e `RNF07`. | Rejeitada |
| **B. Manter a chamada de `150 ms` ao gateway dentro do loop sequencial da partição** | Código sequencial único. | Causa *Head-of-Line Blocking* severo: 500 reservas $\times 150\text{ ms}$ levariam `75 segundos` para esvaziar a fila, violando `RNF03` ($\le 3\text{s}$). | Rejeitada |
| **C. Transactional Outbox + Reserva Serializada por Partição + Cobrança Desacoplada da Partição** | Atende `RNF01` (`202 Accepted` em poucos milissegundos), `RNF07` (zero perda) e processa 500 reservas rapidamente sem bloquear a partição no I/O do gateway. | Maior sofisticação na coordenação de estado do agregado `Order`. | **Adotada** |

---

## 4. Consequências

- **Positivas:**
  - O checkout responde `202 Accepted` em poucos milissegundos mesmo sob pico de 2.000 compradores simultâneos, atendendo com folga ao requisito `RNF01` (`p95 <= 300 ms`).
  - Nenhum evento se perde entre o banco de dados e a mensageria (`RNF07`).
  - O cliente web em Next.js acompanha a evolução do pedido via `GET /api/orders/{id}` até o estado terminal (`Confirmed`, `RejectedOutOfStock` ou `ReservationReleased`).
