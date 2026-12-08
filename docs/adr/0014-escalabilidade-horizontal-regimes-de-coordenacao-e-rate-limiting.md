# ADR 0014 — Escalabilidade Horizontal, Regimes de Coordenação em Múltiplas Instâncias e Rate Limiting (Fatia 6 — Marco 4)

- **Status:** Aceito
- **Data:** 2026-11-28
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 6 (Semana 13) — Implementação de `OE6`, `RNF12` e `RNF17`.

---

## 1. Contexto e Problema

Ao escalar horizontalmente o serviço de loja (`Store.API`) para múltiplas réplicas concorrentes sem coordenação central (`RNF12`), diferentes processos internos exibem requisitos distintos de concorrência:
1. O `OutboxPublisherWorker` precisa distribuir o trabalho entre réplicas sem publicar o mesmo lote em duplicidade;
2. Os consumidores de reserva de estoque precisam preservar a serialização por produto (`OE1`);
3. Tarefas periódicas globais (`ReservationExpirationWorker`) não devem gerar contenção desnecessária entre réplicas;
4. A borda HTTP de checkout precisa de proteção contra abuso por usuário e por IP de origem (`RNF17`).

---

## 2. Classificação por Regime de Coordenação (`OE6` / `RNF12`)

| Componente | Regime de Coordenação Adotado | Mecanismo Técnico |
| :--- | :--- | :--- |
| **1. Endpoints HTTP (`Store.API`)** | *Stateless* + Proteção de Borda (`RNF17`) | Estado persistido no PostgreSQL + `CheckoutRateLimiter` por `CustomerEmail` e por IP (`X-Forwarded-For`), retornando `429 Too Many Requests`. |
| **2. `OutboxPublisherWorker`** | **Reivindicação Concorrente de Trabalho (*Work Claiming*)** | Query `SELECT ... FOR UPDATE SKIP LOCKED` em `PostgresDistributedCoordinator.ClaimAndMarkOutboxBatchAsync`: cada réplica reivindica um subconjunto disjunto de mensagens sem bloquear as demais. |
| **3. Filas de Reserva (`p0..p3`)** | **Exclusividade por Partição (*Single Active Consumer*)** | Filas declaradas no RabbitMQ com `x-single-active-consumer = true`: o broker distribui as 4 partições entre as réplicas ativas e promove automaticamente outra réplica em caso de queda. |
| **4. `ReservationExpirationWorker`** | **Eleição de Líder para Tarefa Única (*Advisory Lock*) + CTE Condicional** | `SELECT pg_try_advisory_lock(88442211)` no PostgreSQL garante que apenas uma réplica execute a varredura por ciclo, apoiada pela cláusula condicional `WHERE status = 'StockReserved'`. |
| **5. Disponibilidade de Catálogo** | **Contagem Atômica e Difusão (*Cache / Redis*)** | Serviço `redis:7-alpine` no ambiente `docker-compose.yml` com invalidação imediata ao esgotar estoque. |
