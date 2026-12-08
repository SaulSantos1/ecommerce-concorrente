# ADR 0012 — Expiração Condicional de Reservas (Saga), Disjuntor (Circuit Breaker) e Dead-Letter Queue (Fatia 4 — Marco 3)

- **Status:** Aceito
- **Data:** 2026-11-28
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 4 (Semana 11 — Marco 3) — Implementação de `OE3`, `OE4`, `RF04`, `RN02`, `RNF09`, `RNF10` e `RNF11`.

---

## 1. Contexto e Problema

Quando uma unidade de estoque escasso é reservada (`StockReserved`), três cenários adversos precisam ser tratados sem violar a invariante `RN01`:
1. **Abandono ou ausência de confirmação de pagamento (`OE4`, `RF04`, `RN02`):** Se o pagamento não for confirmado dentro da validade de 15 minutos da reserva, a unidade não pode ficar retida indefinidamente; precisa retornar ao estoque sem risco de devolução duplicada caso um webhook chegue no mesmo instante.
2. **Indisponibilidade do Gateway de Pagamentos (`RNF09`, `RNF10`):** Se o gateway externo cair ou responder lentamente, a `Store.API` não pode sofrer falha em cascata nem continuar bombardeando o serviço degradado.
3. **Mensagens Irrecuperáveis / Venenosas (`RNF11`):** Mensagens corrompidas não podem bloquear a fila particionada nem desaparecer silenciosamente sem auditoria da causa.

---

## 2. Decisões Arquiteturais Adotadas

### 2.1. Expiração e Compensação Condicional Atômica via CTE (`OE4`, `RF04`, `RN02`)
- Ao reservar estoque (`Order.ReserveStock`), o pedido recebe `ReservedAt` e `ReservationExpiresAt = ReservedAt + 15min` (indexado parcialmente por `idx_orders_expired_reservations WHERE status = 'StockReserved'`).
- O `ReservationExpirationWorker` executa a CTE atômica `TryConditionalExpireReservationAsync`:
  ```sql
  WITH expired_order AS (
      UPDATE orders
      SET status = 'ReservationReleased', failure_reason = @Reason, version = version + 2, updated_at = NOW()
      WHERE id = @OrderId AND status = 'StockReserved'
      RETURNING product_id
  )
  UPDATE products SET stock_quantity = stock_quantity + 1
  WHERE id IN (SELECT product_id FROM expired_order);
  ```
- Dessa forma, a devolução de `+1` ao estoque só ocorre se a linha do pedido efetivamente transitar de `StockReserved` para `ReservationReleased`, tornando impossível a devolução duplicada de estoque. Em seguida, a intenção de cobrança é cancelada no gateway (`POST /api/payments/{orderId}/cancel`).

### 2.2. Disjuntor (*Circuit Breaker*) e Degradação Graciosa (`RNF09`, `RNF10`)
- O `PaymentGatewayCircuitBreaker` monitora falhas consecutivas de infraestrutura (HTTP 5xx / Timeout). Ao atingir o limiar (`FailureThreshold`), transita para `Open`, suprimindo chamadas imediatas ao gateway (contabilizadas em `SuppressedCallsCount`) e transitando gradualmente para `HalfOpen` após `BreakDuration`.
- Enquanto o disjuntor está aberto, o checkout continua respondendo `202 Accepted` e as reservas permanecem em estado de aguardo (`StockReserved`) sem falha em cascata (`RNF09`).

### 2.3. Fila de Mensagens Mortas Auditável (`RNF11`)
- Mensagens irrecuperáveis após as tentativas previstas são encaminhadas à tabela `dead_letter_messages` (e fila DLQ) com registro obrigatório de `failure_reason`, `exception_type`, `retry_count` e `payload`.
