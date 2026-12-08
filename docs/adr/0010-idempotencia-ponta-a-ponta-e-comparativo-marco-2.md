# ADR 0010 — Idempotência de Ponta a Ponta, Versão de Agregado e Comparativo Marco 1 vs. Marco 2 (Fatia 3)

- **Status:** Aceito
- **Data:** 2026-11-09
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 3 (Semanas 8 e 9) — Idempotência na interface (`RN07`, `RNF06`), controle de versão de agregado (`RN05`), deduplicação nos consumidores e comparação quantitativa entre a Estratégia 1 (Transacional SQL — Marco 1) e a Estratégia 2 (Fila Particionada Assíncrona — Marco 2) sob carga idêntica (`OE1`).

---

## 1. Contexto e Problema

Ao introduzirmos processamento assíncrono e mensageria (ADR 0009), surgem três condições clássicas de sistemas distribuídos que precisam ser tratadas para preservar a invariante `RN01`:
1. **Retentativas de cliente na borda HTTP (`RN07`):** O comprador (ou cliente HTTP sob latência de rede) pode reenviar a mesma requisição `POST /api/checkout/async`. Sem proteção por chave de idempotência, duas ordens distintas seriam abertas para a mesma intenção de compra.
2. **Entrega *At-Least-Once* do Broker e do Outbox (`RNF06`):** O `OutboxPublisherWorker` ou o RabbitMQ podem entregar o mesmo `OrderSubmittedEvent` mais de uma vez em caso de falha de rede antes do `ACK`.
3. **Eventos Fora de Ordem ou Obsoletos (`RN05`):** Um evento referente à versão `v1` de um pedido não pode produzir efeito caso o agregado `Order` já tenha avançado para uma versão superior (`v2`, `v3`, `v4`).

---

## 2. Decisões Arquiteturais Adotadas

### 2.1. Idempotência na Interface HTTP (`idempotency_keys` — `RN07` / `RNF06`)
- A `Store.API` aceita o cabeçalho `Idempotency-Key` em `/api/checkout/async` e `/api/checkout`.
- A verificação e a gravação (`INSERT INTO idempotency_keys ... ON CONFLICT (key) DO NOTHING`) ocorrem **em uma única CTE SQL atômica** com a criação do pedido e da mensagem do Outbox (`OrderRepository.CreateWithOutboxAsync`).
- Caso duas ou mais requisições concorrentes cheguem no mesmo milissegundo com a mesma `Idempotency-Key`, apenas uma instrução cria o pedido; as demais recebem o exato `orderId` e payload da primeira execução com cabeçalho `X-Idempotent-Replay: true`.

### 2.2. Idempotência no Consumidor (`processed_messages` — `RNF06`) e Versão de Agregado (`RN05`)
- O agregado `Order` mantém a propriedade `Version` (inicializada em `1` e incrementada a cada transição de estado válida).
- Antes de executar qualquer reserva no banco, o `StockReservationProcessor`:
  1. Verifica `order.IsEventVersionStale(evt.AggregateVersion)` (`RN05`): se a versão do evento for inferior à versão vigente do pedido (ou se o pedido já não estiver em `Created`), o evento é descartado sem efeito;
  2. Executa `INSERT INTO processed_messages (message_id, consumer_name, ...) ON CONFLICT DO NOTHING` (`RNF06`): se `affectedRows == 0`, a entrega duplicada é ignorada sem tocar no estoque.

---

## 3. Alternativas Consideradas

| Alternativa | Prós | Contras | Decisão |
| :--- | :--- | :--- | :--- |
| **A. Cache de idempotência apenas em memória local da API** | Rápido e sem escrita extra no banco. | Perde o estado se o processo reiniciar e não protege quando houver múltiplas réplicas (Fatia 6 — `RNF12`). | Rejeitada |
| **B. Persistência atômica de `idempotency_keys` e `processed_messages` no PostgreSQL com `ON CONFLICT DO NOTHING`** | Consistência transacional com o pedido e o Outbox; funciona com múltiplas instâncias sem coordenação externa adicional. | Pequeno custo adicional de índice primário no PostgreSQL. | **Adotada** |

---

## 4. Comparativo Quantitativo Experimental: Marco 1 vs. Marco 2 (`OE1`)

Ambas as estratégias foram submetidas ao mesmo cenário de Flash Sale definido no `RNF05`: **2.000 compradores concorrentes (`200 VUs`) disputando 500 unidades de estoque** (demanda de $4\times$ a oferta):

| Métrica / Indicador (`OE1`) | Marco 1 — Estratégia 1 (Transacional Síncrono) | Marco 2 — Estratégia 2 (Assíncrono + Outbox + Fila Particionada) | Evolução / Ganho Obtido |
| :--- | :--- | :--- | :--- |
| **Endpoint Avaliado** | `POST /api/checkout/sync` | `POST /api/checkout/async` | Desacoplamento HTTP (`202 Accepted`) |
| **Latência HTTP Mediana (`p50`) — `k6`** | `1.650,00 ms` (`1,65 s`) | `141,71 ms` | **$-91,4\%$** ($11,6\times$ mais rápido) |
| **Latência HTTP `p90` — `k6`** | `3.960,00 ms` (`3,96 s`) | `238,94 ms` | **$-94,0\%$** ($16,6\times$ mais rápido) |
| **Latência HTTP `p95` (`RNF01` $\le 300\text{ ms}$) — `k6`** | `5.490,00 ms` (`5,49 s`) ❌ | **`275,90 ms`** ✅ | **$-95,0\%$** ($19,9\times$ mais rápido — **Aprovado no RNF01**) |
| **Latência HTTP `p99` (`RNF01` $\le 800\text{ ms}$) — `k6`** | `7.920,00 ms` (`7,92 s`) ❌ | **`363,67 ms`** ✅ | **$-95,4\%$** ($21,8\times$ mais rápido — **Aprovado no RNF01**) |
| **Vazão de Recepção no Pico (Runner Nativo)** | `158,63 req/s` (`12,61 s`) | **`741,56 req/s`** (`2,70 s`) | **$+367,5\%$** ($4,67\times$ maior capacidade de absorção) |
| **Invariante Universal `RN01` (`oversoldUnits`)** | `0` (`100%` íntegro) ✅ | `0` (`100%` íntegro) ✅ | Preservação absoluta em ambas as arquiteturas |
| **Totalidade Vendida (`RNF05` — `confirmedOrders`)** | `500 / 500` ✅ | `500 / 500` ✅ | `1.500` rejeitados por `OutOfStock` sem perda de venda |
| **Perda de Mensagens no Outbox (`RNF07`)** | N/A (fluxo síncrono) | `0` (`unprocessedOutboxMessages = 0`) ✅ | Zero eventos perdidos entre banco e broker |
| **Taxa de Erro HTTP 5xx (`RNF08` $< 0,1\%$)** | `0,00%` (`0 / 2.000`) ✅ | `0,00%` (`0 / 2.000`) ✅ | Resiliência total sob rajada de $4\times$ a oferta |

---

## 5. Consequências

- **Positivas:**
  - Cumprimento simultâneo de **todas as metas de desempenho e consistência** (`RNF01`, `RNF04`, `RNF05`, `RNF06`, `RNF07` e `RNF08`), reduzindo o `p95` do checkout sob disputa extrema de `5.490 ms` para `275,90 ms` (`-95,0%`).
  - Eliminação completa do *Head-of-Line Blocking* causado pela chamada externa ao `PaymentGateway.API` no caminho crítico HTTP (Seção 6.2).
- **Negativas / Trade-offs:**
  - A confirmação final do pedido passa a ser assíncrona (consistência eventual controlada entre `202 Accepted` e o estado terminal `Confirmed` ou `RejectedOutOfStock`), exigindo consulta de status via `GET /api/orders/{id}` pelo front-end.
