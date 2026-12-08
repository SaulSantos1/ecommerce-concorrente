# ADR 0008 — Instrumentação Básica, Scripts k6 e Medição da Base de Comparação (Fatia 2 — Marco 1)

- **Status:** Aceito
- **Data:** 2026-11-09
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 2 (Semanas 4 e 5) — Elaboração dos cenários de teste de carga em `k6`, instrumentação básica e execução da carga sobre a estratégia transacional no banco de dados relacional (**Marco 1**).

---

## 1. Contexto e Problema

A metodologia por fatias verticais do projeto (Seções 9 e 10 da proposta) estabelece que a introdução do processamento assíncrono por fila particionada (Fatia 3) deve ser precedida pela **medição quantitativa da estratégia transacional síncrona** sobre o PostgreSQL (**Marco 1**). Sem essa base de comparação medida sob a mesma condição de carga (**2.000 compradores disputando 500 unidades**, com demanda equivalente a $4\times$ o estoque disponível — `RNF05`), a adoção da segunda estratégia de concorrência seria apenas afirmada, e não demonstrada empiricamente (`OE1`).

Adicionalmente, nossa primeira bateria exploratória revelou que o limite padrão de conexões do PostgreSQL (`max_connections = 100`) e do pool Npgsql (`Maximum Pool Size = 100`) gerava erro de conexão sob rajadas simultâneas de 200 requisições, mascarando a capacidade real do lock transacional do banco.

---

## 2. Decisões Arquiteturais Adotadas

### 2.1. Propagação de Identificador de Correlação (`X-Correlation-Id`) e Instrumentação em Memória
1. **`CorrelationIdMiddleware` (`Store.API`):**
   - Intercepta todas as requisições HTTP, preservando o cabeçalho `X-Correlation-Id` enviado pelo cliente (ou gerando um identificador único quando omitido), anexando-o ao escopo de logs (`ILogger.BeginScope`) e devolvendo-o no cabeçalho da resposta (`RNF13`).
   - Contabiliza automaticamente respostas HTTP `5xx` e exceções não tratadas para aferição contínua do requisito `RNF08` (taxa de erro de servidor $< 0,1\%$).
2. **`StoreMetricsTracker` e `DiagnosticsEndpoints` (`/api/diagnostics`):**
   - Implementado coletor thread-safe baseado em operações atômicas (`Interlocked`) para contabilizar vazão, latência média e distribuição de desfechos (`CONFIRMED`, `OUT_OF_STOCK`, `PAYMENT_REJECTED`, `SERVER_ERROR`) sem impor contenção de lock às threads de negócio.
   - Exposto o endpoint `GET /api/diagnostics/invariant/{productId}` para permitir que o `teardown()` dos scripts `k6` consulte diretamente o estado autoritativo no PostgreSQL ao final de cada teste e verifique programaticamente os critérios da Seção 11.2:
     - `confirmedOrders === initialStock` (`RNF05`);
     - `currentStock === 0` e `stockNeverNegative === true` (`RN01`);
     - `oversoldUnits === 0` e `invariantRN01Valid === true` (`RNF04`).
   - Exposto o endpoint `POST /api/diagnostics/reset-product` para que o `setup()` do `k6` prepare de forma determinística e isolada o lote de **500 unidades** antes de cada bateria.

### 2.2. Dimensionamento do Pool de Conexões para a Estratégia Transacional
- Ajustado o serviço `postgres` no `docker-compose.yml` com `max_connections=300` e configurado `Maximum Pool Size=200` na string de conexão Npgsql da `Store.API`, eliminando falhas por exaustão prematura de conexões sob 200 usuários virtuais concorrentes.

### 2.3. Suíte Executável de Scripts `k6` (`tests/k6/`)
Foram criados três scripts `k6` versionados e integrados ao `docker-compose.yml` (sob o profile `loadtest`):
1. `tests/k6/catalog-rnf02.js`: Valida a vazão sustentada de leitura do catálogo (`RNF02` $\ge 500\text{ req/s}$ e `RNF08` $< 0,1\%$ de erro).
2. `tests/k6/flash-sale-marco1.js`: Executa o cenário canônico do **Marco 1** (**2.000 compradores disputando 500 unidades**), segregando os percentis de latência entre compras confirmadas (`checkout_confirmed_duration_ms`) e rejeitadas por esgotamento (`checkout_out_of_stock_duration_ms`), com verificação automatizada da invariante no `teardown()`.
3. `tests/k6/compensation-rn06.js`: Valida concorrentemente a liberação de reserva por pagamento recusado (`RN06`) e a revenda integral das unidades devolvidas.

---

## 3. Alternativas Consideradas

| Alternativa | Prós | Contras | Decisão |
| :--- | :--- | :--- | :--- |
| **A. Verificação manual no banco via `psql` após o teste de carga** | Sem código adicional na API. | Sujeita a erro humano; impede que o próprio `k6` reprove automaticamente a execução via `thresholds` caso a invariante `RN01` seja violada. | Rejeitada |
| **B. Endpoint de auditoria `/api/diagnostics/invariant/{id}` consumido pelo `teardown()` do `k6`** | Validação 100% automatizada como threshold binário (`invariant_rn01_preserved: ['rate==1.0']`) dentro do próprio relatório do `k6`. | Requer endpoint administrativo/diagnóstico na API. | **Adotada** |
| **C. Introduzir OpenTelemetry + Prometheus + Grafana já na Fatia 2** | Dashboards visuais completos desde cedo. | Antecipa escopo da Fatia 6 (Semana 14) e adiciona sobrecarga de contêineres antes da comparação central do Marco 1 e Marco 2. | Adiada para a Fatia 6 conforme cronograma |

---

## 4. Resultados Medidos no Marco 1 (`grafana/k6` — 2.000 Compradores vs. 500 Unidades)

A execução oficial do script [`tests/k6/flash-sale-marco1.js`](../../tests/k6/flash-sale-marco1.js) produziu a base de comparação empírica da **Estratégia 1 (Reserva Transacional SQL Síncrona)**:

| Métrica (`grafana/k6`) | Valor Medido (Marco 1) | Requisito / Critério | Status |
| :--- | :---: | :--- | :---: |
| **Compradores Simultâneos / Iterações** | `2.000` (`200 VUs`) | Seção 1 / Seção 2.2 | ✅ |
| **Estoque Inicial (`INITIAL_STOCK`)** | `500 unidades` | Demanda = $4\times$ estoque (`RNF05`) | ✅ |
| **Pedidos Confirmados (`Confirmed`)** | **`500`** | `confirmedOrders == 500` (`RNF05`) | ✅ |
| **Rejeições por Esgotamento (`OUT_OF_STOCK`)** | **`1.500`** | Resposta específica HTTP `422` (`RF02`) | ✅ |
| **Estoque Final (`currentStock`)** | **`0`** | Nunca negativo (`RN01`) | ✅ |
| **Unidades Vendidas Acima do Estoque (`oversoldUnits`)** | **`0`** | Invariante binária (`RN01` / `RNF04`) | ✅ |
| **Taxa de Erro de Servidor (`5xx`)** | **`0,00%` (`0 / 2.000`)** | `< 0,1%` (`RNF08`) | ✅ |
| **Vazão Global de Checkout (`http_reqs`)** | **`151,36 req/s`** | Duração total: `13,2 s` | Baseline |
| **Latência Global (`http_req_duration`)** | `p50 = 441,85 ms` \| `p90 = 5,28 s` \| **`p95 = 5,49 s`** | Alvo final `RNF01`: `p95 <= 300 ms` | ⚠️ Gargalo Síncrono |
| **Latência de Compras Confirmadas (`500 reqs`)** | `p50 = 2,89 s` \| `p90 = 5,68 s` \| **`p95 = 5,85 s`** | Acoplado ao gateway (`150 ms`) + lock SQL | ⚠️ Gargalo Síncrono |
| **Latência de Esgotamento (`1.500 reqs`)** | `p50 = 223,38 ms` \| `p90 = 1,56 s` \| **`p95 = 3,29 s`** | Rejeição direta no PostgreSQL | Baseline |

---

## 5. Consequências

- **Positivas:**
  - O **Marco 1** está formalmente medido, documentado e 100% reproduzível via `grafana/k6` com verificação binária automatizada da invariante `RN01` ao final de cada execução (`4.005 / 4.005 checks` aprovados, `0,00%` de erro `5xx`).
  - A separação das curvas de latência entre `CONFIRMED` (`p95 = 5,85 s`) e `OUT_OF_STOCK` (`p95 = 3,29 s`) comprova quantitativamente o custo de manter a requisição HTTP bloqueada aguardando o lock de linha no PostgreSQL e a chamada síncrona ao gateway de pagamentos.
- **Negativas / Motivação Empírica para a Fatia 3 (Marco 2):**
  - Embora a estratégia transacional síncrona preserve `RN01` (`RNF04`), `RNF05` e `RNF08` com perfeição após o dimensionamento do pool de conexões, sua latência sob 2.000 compradores (`p95 = 5,49 s`) viola em mais de $18\times$ o requisito não funcional `RNF01` (`p95 <= 300 ms`). Essa evidência empírica fundamenta diretamente a introdução da **Fatia 3 (Checkout Assíncrono + Transactional Outbox + Fila Particionada no RabbitMQ)**.
