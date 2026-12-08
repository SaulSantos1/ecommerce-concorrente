# ADR 0015 — Observabilidade de Ponta a Ponta, Propagação de Correlação pela Fila e Exposição Prometheus (Fatia 6 — Marco 4)

- **Status:** Aceito
- **Data:** 2026-11-28
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 6 (Semanas 14 a 16 — Marco 4) — Implementação de `RNF13`, `RNF14` e consolidação final (`OE7`, `OE8`).

---

## 1. Contexto e Problema

Em uma arquitetura orientada a eventos com `Transactional Outbox`, filas particionadas no RabbitMQ e chamadas assíncronas ao `PaymentGateway.API`, rastrear o ciclo de vida de uma compra exige:
1. **`RNF13`:** Propagar o identificador de correlação (`X-Correlation-Id`) desde a requisição HTTP inicial do comprador, passando pelo registro no `outbox_messages`, pelos cabeçalhos AMQP da fila no RabbitMQ, pelo `StockReservationProcessor` e até a chamada HTTP ao `PaymentGateway.API`.
2. **`RNF14`:** Expor métricas operacionais (taxa de requisição, taxa de erro, duração de checkout, chamadas suprimidas pelo disjuntor, eventos duplicados descartados por idempotência, reservas expiradas e mensagens na DLQ) em formato padrão consultável por ferramentas de monitoramento (Prometheus / Grafana).

---

## 2. Decisões Arquiteturais Adotadas

1. **Propagação Transversal de `X-Correlation-Id` (`RNF13`):**
   - O `CorrelationIdMiddleware` captura ou gera o `X-Correlation-Id` na entrada HTTP;
   - O `CheckoutEndpoints` grava o `CorrelationId` tanto em `OrderSubmittedEvent` quanto em `outbox_messages.correlation_id`;
   - O `PartitionedEventBus` injeta `properties.CorrelationId` no RabbitMQ;
   - O `StockReservationProcessor` e o `HttpPaymentGatewayClient` propagam o cabeçalho `X-Correlation-Id` até o `PaymentGateway.API`.
2. **Endpoint Nativo OpenMetrics / Prometheus (`GET /metrics` — `RNF14`):**
   - Exposto em `DiagnosticsEndpoints.cs` (`text/plain; version=0.0.4`), permitindo coleta contínua pelo container `prom/prometheus` configurado em `scripts/observability/prometheus.yml` e visualização no `grafana/grafana`.
