# Relatório Final Consolidado — Plataforma de Venda com Estoque Escasso (Marcos 1 a 4)

- **Projeto:** Plataforma de Venda com Estoque Escasso — Cafés Especiais
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Data:** 2026-11-28
- **Escopo:** Consolidação final das **Fatias 1 a 6 (Semanas 1 a 16)** e dos **4 Marcos de Controle (`Marco 1`, `Marco 2`, `Marco 3` e `Marco 4`)**, reunindo as evidências experimentais e a verificação automatizada de todos os objetivos (`OE1`–`OE8`), requisitos funcionais (`RF01`–`RF05`), regras de negócio (`RN01`–`RN08`) e requisitos não funcionais (`RNF01`–`RNF18`).

---

## 1. Síntese dos 4 Marcos de Controle (Seção 10.1 da Proposta)

| Marco | Fatia / Semanas | Objetivo Principal | Resultado Obtido e Evidência |
| :--- | :---: | :--- | :--- |
| **Marco 1** | Fatia 2 (Sem. 4–5) | Base de comparação medida sobre a Estratégia 1 (Controle Transacional Síncrono no PostgreSQL). | `500` vendidos, `1.500` `OUT_OF_STOCK`, **`0` *overselling* (`RN01` 100%)**, porém `p95 = 5.490 ms` devido ao *Head-of-Line Blocking* do gateway síncrono (`150 ms`). |
| **Marco 2** | Fatia 3 (Sem. 6–9) | Comparação quantitativa com a Estratégia 2 (Checkout Assíncrono `202` + *Transactional Outbox* + Fila Particionada RabbitMQ — `OE1`, `OE2`). | **`p95 = 275,90 ms` ($\le 300\text{ ms}$)** e **`p99 = 363,67 ms` ($\le 800\text{ ms}$)** — redução de **95,0%** na latência e ganho de **4,67x** na vazão (`741,56 req/s`), mantendo `0` *overselling* e `0` perda no Outbox (`RNF07`). |
| **Marco 3** | Fatia 4 (Sem. 10–11) | Tratamento determinístico dos **7 modos de falha** na integração externa, Webhook `HMAC-SHA256`, Disjuntor, DLQ e Saga de Expiração (`OE3`, `OE4`). | **7 modos de falha 100% verificados** em `Marco3FailureModesTests.cs`: 3 meios tokenizados (`Card`, `Pix`, `Boleto`), anti-*replay*, *Retry* idempotente, *Circuit Breaker* com contagem de chamadas suprimidas, expiração condicional sem devolução dupla e DLQ classificada. |
| **Marco 4** | Fatias 5–6 (Sem. 12–16) | Conciliação Diária por Arquivo (ETL — `OE5`), Escalabilidade Horizontal Multi-Instância (`OE6`), Observabilidade Ponta a Ponta e Consolidação (`OE7`, `OE8`). | Conciliação nas **5 categorias (`RF05`)** respeitando **`RN08`** (`ReconciliationIntegrationTests.cs`) + Coordenação multi-réplica (`FOR UPDATE SKIP LOCKED`, `x-single-active-consumer`, `pg_try_advisory_lock`), *Rate Limiting* (`RNF17`), propagação de `X-Correlation-Id` pela fila (`RNF13`) e métricas Prometheus `/metrics` (`RNF14`) (`Marco4ScalabilityAndObservabilityTests.cs`). |

---

## 2. Resultados da Suíte de Testes Automatizados (`dotnet test PlataformaEstoqueEscasso.slnx`)

- **`Store.Domain.Tests`:** `36 / 36` aprovados (`0` falhas)
- **`Store.IntegrationTests`:** `25 / 25` aprovados (`0` falhas)
- **Total:** **`61 / 61` testes automatizados aprovados (`100%`)**.
