# Relatório Comparativo de Desempenho e Consistência — Marco 1 vs. Marco 2 (Fatia 3)

- **Projeto:** Plataforma de Venda com Estoque Escasso — Cafés Especiais
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Data:** 2026-11-09
- **Escopo:** Avaliação experimental comparativa entre a **Estratégia 1 (Controle Transacional Síncrono no Banco — Marco 1)** e a **Estratégia 2 (Checkout Assíncrono + Transactional Outbox + Fila Particionada por Produto no RabbitMQ — Marco 2)** sob carga idêntica (`OE1`, `OE2`, `RNF01`, `RNF03`, `RNF04`, `RNF05`, `RNF06`, `RNF07`, `RNF08`).

---

## 1. Sumário Executivo

Na **Fatia 1 e Fatia 2 (Marco 1)**, provamos que o controle transacional síncrono no PostgreSQL (`UPDATE products SET stock_quantity = stock_quantity - 1 WHERE id = @ProductId AND stock_quantity >= 1`) preserva **100% da invariante universal de estoque (`RN01`)** com zero *overselling*, mas sofre de **Head-of-Line Blocking** no caminho crítico HTTP devido à chamada síncrona ao `PaymentGateway.API` (`150 ms` de latência por cobrança), elevando o `p95` do checkout sob disputa de 2.000 compradores para **`5.490 ms` (`5,49 s`)** — $18,3\times$ acima da meta `RNF01` ($\le 300\text{ ms}$).

Na **Fatia 3 (Marco 2)**, refatoramos a arquitetura introduzindo:
1. **Recepção Assíncrona (`POST /api/checkout/async` $\rightarrow$ `202 Accepted`):** Desacoplamento imediato entre a recepção do pedido e o processamento externo de pagamento;
2. **Padrão Transactional Outbox (`OE2`, `RNF07`):** Persistência atômica (em única CTE SQL) do pedido (`orders`), da chave de idempotência (`idempotency_keys`) e do evento `OrderSubmittedEvent` (`outbox_messages`), com despacho assíncrono pelo `OutboxPublisherWorker`;
3. **Mensageria Particionada por Produto (`OE1`):** Publicação determinística por hash FNV-1a do `ProductId` em 4 filas particionadas no RabbitMQ (`store.orders.reservation.p0..p3` com `x-single-active-consumer = true`), serializando a reserva de estoque por produto sem bloquear a fila durante a chamada HTTP de `150 ms` ao gateway de pagamentos (Seção 6.2);
4. **Idempotência Ponta a Ponta e Versão de Agregado (`RN05`, `RN07`, `RNF06`):** Deduplicação transacional na borda HTTP (`Idempotency-Key`) e nos consumidores (`processed_messages` + `Order.Version`).

### Resultado Principal
Sob a mesma rajada de **2.000 compradores simultâneos (`200 VUs`) disputando 500 unidades** no `grafana/k6`:
- A latência `p95` caiu de **`5.490,00 ms`** (Marco 1) para **`275,90 ms`** (Marco 2) — uma **redução de 95,0% ($19,9\times$ mais rápido)**, cumprindo rigorosamente a meta `RNF01` ($\le 300\text{ ms}$);
- A latência `p99` caiu de **`7.920,00 ms`** (Marco 1) para **`363,67 ms`** (Marco 2) — uma **redução de 95,4% ($21,8\times$ mais rápido)**, cumprindo com ampla margem a meta `RNF01` ($\le 800\text{ ms}$);
- A vazão de absorção de pico no runner nativo saltou de **`158,63 req/s`** (`12,61 s`) para **`741,56 req/s`** (`2,70 s`) — um **ganho de 4,67x ($+367,5\%$)**;
- **Todos os `4.006 / 4.006` checks (`100,00%`) e todos os thresholds do `grafana/k6` foram aprovados**, com `500` pedidos confirmados, `1.500` rejeitados por esgotamento (`RejectedOutOfStock`), `0` unidades vendidas além do estoque (`oversoldUnits = 0`) e `0` mensagens pendentes no Outbox (`unprocessedOutboxMessages = 0`).

---

## 2. Comparativo Quantitativo Direto: Marco 1 vs. Marco 2 (`OE1`)

### 2.1. Resultados Consolidados via `grafana/k6` (2.000 Compradores vs. 500 Unidades — 200 VUs)

| Métrica / Indicador | Marco 1 — Síncrono Transacional (`flash-sale-marco1.js`) | Marco 2 — Assíncrono Particionado + Outbox (`flash-sale-marco2-async.js`) | Variação / Ganho | Status `RNF` (Marco 2) |
| :--- | :--- | :--- | :--- | :--- |
| **Total de Compradores / Estoque** | `2.000` / `500` ($4\times$) | `2.000` / `500` ($4\times$) | Cenário idêntico (`RNF05`) | — |
| **Latência HTTP Média (`avg`)** | `1.980,00 ms` | **`151,93 ms`** | **$-92,3\%$** ($13,0\times$ menor) | — |
| **Latência HTTP Mediana (`p50`)** | `1.650,00 ms` | **`141,71 ms`** | **$-91,4\%$** ($11,6\times$ menor) | — |
| **Latência HTTP `p90`** | `3.960,00 ms` | **`238,94 ms`** | **$-94,0\%$** ($16,6\times$ menor) | — |
| **Latência HTTP `p95` (Meta $\le 300\text{ ms}$)** | `5.490,00 ms` ❌ | **`275,90 ms`** ✅ | **$-95,0\%$** ($19,9\times$ menor) | **Aprovado (`RNF01`)** |
| **Latência HTTP `p99` (Meta $\le 800\text{ ms}$)** | `7.920,00 ms` ❌ | **`363,67 ms`** ✅ | **$-95,4\%$** ($21,8\times$ menor) | **Aprovado (`RNF01`)** |
| **Latência HTTP Máxima (`max`)** | `8.460,00 ms` | **`506,47 ms`** | **$-94,0\%$** ($16,7\times$ menor) | — |
| **Janela de Ingestão HTTP (2.000 reqs)** | `20,2 s` | **`1,9 s`** | **$-90,6\%$** ($10,6\times$ mais rápido) | — |
| **Taxa de Erro HTTP 5xx (`RNF08` $< 0,1\%$)** | `0,00%` (`0 / 2.000`) | **`0,00%` (`0 / 2.000`)** | Zero falhas de servidor | **Aprovado (`RNF08`)** |
| **Checks Automatizados `k6`** | `4.005 / 4.005` (`100%`) | **`4.006 / 4.006` (`100%`)** | `100%` de conformidade | **Aprovado** |

### 2.2. Comparativo Head-to-Head no Runner Nativo `.NET 10` (Sem Proxy `host.docker.internal`)

| Métrica (Runner Nativo 200 VUs) | Marco 1 (`POST /api/checkout/sync`) | Marco 2 (`POST /api/checkout/async`) | Ganho Direto |
| :--- | :--- | :--- | :--- |
| **Tempo Total de Recepção (2.000 reqs)** | `12.607,86 ms` (`12,61 s`) | **`2.697,03 ms` (`2,70 s`)** | **$4,67\times$ mais rápido** |
| **Throughput de Recepção (RPS)** | `158,63 req/s` | **`741,56 req/s`** | **$+367,5\%$ de vazão** |
| **Latência `p50`** | `93,24 ms` (Confirmados: `2.534,05 ms`) | **`234,70 ms`** | Elimina cauda longa dos confirmados |
| **Latência `p90`** | `4.562,13 ms` (Confirmados: `8.010,60 ms`) | **`453,64 ms`** | **$-90,1\%$** ($10,1\times$ menor) |
| **Latência `p95`** | `7.817,31 ms` (Confirmados: `8.404,53 ms`) | **`536,54 ms`** | **$-93,1\%$** ($14,6\times$ menor) |
| **Latência `p99`** | `8.447,64 ms` (Confirmados: `8.498,83 ms`) | **`723,02 ms`** | **$-91,4\%$** ($11,7\times$ menor) |

---

## 3. Auditoria da Invariante Universal de Estoque (`RN01`) e Outbox (`RNF07`)

Ao término da execução do `tests/k6/flash-sale-marco2-async.js`, o endpoint de auditoria `/api/diagnostics/invariant/77777777-7777-7777-7777-777777777777?initialStock=500` retornou o estado consolidado do PostgreSQL:

```json
{
  "productId": "77777777-7777-7777-7777-777777777777",
  "productName": "Microlote Geisha Reserva — Marco 2 Assíncrono Particionado (500 unidades)",
  "initialStockReference": 500,
  "currentStock": 0,
  "confirmedOrders": 500,
  "activeStockReservedOrders": 0,
  "reservationReleasedOrders": 0,
  "rejectedOutOfStockOrders": 1500,
  "createdPendingOrders": 0,
  "paymentFailedOrders": 0,
  "unprocessedOutboxMessages": 0,
  "inFlightPayments": 0,
  "oversoldUnits": 0,
  "stockNeverNegative": true,
  "invariantRN01Valid": true,
  "auditedAt": "2026-11-10T01:56:12.9411872+00:00"
}
```

Verificação matemática da Invariante Universal (`RN01`):

$$\text{currentStock } (0) + \text{activeStockReservedOrders } (0) + \text{confirmedOrders } (500) = \text{initialStockReference } (500)$$

$$\text{confirmedOrders } (500) + \text{rejectedOutOfStockOrders } (1.500) = \text{Total de Compradores } (2.000)$$

---

## 4. Validação de Engenharia e Testes Automatizados (Fatia 3)

| Camada de Validação | Quantidade de Testes | Resultado | Escopo Verificado |
| :--- | :--- | :--- | :--- |
| **`Store.Domain.Tests`** | `34` testes unitários | **100% Aprovados** | Máquina de estados do pedido (`Created`, `StockReserved`, `RejectedOutOfStock`, `Confirmed`, `ReservationReleased`), incremento de `Version` e detecção de eventos obsoletos (`RN05`). |
| **`Store.IntegrationTests`** | `14` testes de integração (`Testcontainers`) | **100% Aprovados** | Atomicidade do Transactional Outbox (`OE2` / `RNF07`), deduplicação por `Idempotency-Key` (`RN07`), deduplicação de consumidor (`processed_messages` — `RNF06`), descarte de versão antiga (`RN05`) e invariante `RN01`. |
| **`tests/k6/flash-sale-marco2-async.js`** | `4.006` verificações sob carga (`200 VUs`) | **100% Aprovados** | `p95 = 275,90 ms <= 300 ms` (`RNF01`), `p99 = 363,67 ms <= 800 ms` (`RNF01`), `0%` erro 5xx (`RNF08`), `500` vendas confirmadas (`RNF05`) e `0` mensagens pendentes no Outbox (`RNF07`). |
| **Build Front-end Next.js (`src/web`)** | Compilação TypeScript + Static Generation | **100% Aprovado** | Integração de `/api/checkout/async` com cabeçalho `Idempotency-Key` e polling automático em `/api/orders/{id}`. |

---

## 5. Conclusão Arquitetural (`OE1` e `OE2`)

A transição do **Marco 1 (Síncrono Transacional)** para o **Marco 2 (Assíncrono Particionado com Transactional Outbox)** comprovou empiricamente a hipótese central do projeto:
1. **Por que o Marco 1 falhava no `RNF01`:** Apesar de proteger o estoque contra *overselling*, o acoplamento síncrono com o `PaymentGateway.API` (`150 ms`) transformava o checkout em uma fila implícita de threads e conexões HTTP, levando o `p95` a `5,49 s`.
2. **Como o Marco 2 resolveu o gargalo sem abrir mão da consistência:** Ao gravar o pedido e o evento `OrderSubmittedEvent` em uma única transação local (`CreateWithOutboxAsync`), responder `202 Accepted` imediatamente e delegar a reserva para filas particionadas por `ProductId` no RabbitMQ (disparando o pagamento de `150 ms` fora do caminho de bloqueio da partição), o sistema atingiu **`p95 = 275,90 ms` e `p99 = 363,67 ms`**, mantendo **zero overselling (`RN01`)** e **zero perda de mensagens (`RNF07`)**.
