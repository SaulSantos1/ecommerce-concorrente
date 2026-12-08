# Relatório de Teste de Carga e Desempenho — Fatia 1 (Arquitetura Síncrona)

**Projeto:** Plataforma de Venda com Estoque Escasso (Cafés Especiais)  
**Responsável:** Saul Santos (`saulmarinho@example.com.br`)  
**Escopo Avaliado:** Fatia 1 — Fundação Funcional, Reserva Condicional Atômica SQL e Integração Síncrona com Gateway de Pagamentos  
**Data da Execução:** Outubro de 2026  

---

## 1. Objetivo do Teste de Carga

Avaliar empiricamente o comportamento da **Fatia 1 (arquitetura puramente síncrona)** sob diferentes perfis de concorrência, validando:
1. **Preservação estrita do Invariante Fundamental de Estoque (`RN01`)** sob contenção severa de linha (*row-level lock contention*) no PostgreSQL 16:
   $$\text{stock\_quantity}(p) \ge 0 \quad \land \quad \text{initial\_stock}(p) - \text{stock\_quantity}(p) = \text{Confirmed}(p)$$
2. **Eficácia da Reserva Condicional Atômica (`RF02` / `RN03`)** via `UPDATE products SET stock_quantity = stock_quantity - 1 WHERE id = @ProductId AND stock_quantity > 0`.
3. **Integridade da Compensação Transacional (`RN06`)** quando pagamentos são recusados pelo gateway externo (`StockReserved` $\rightarrow$ `PaymentFailed` $\rightarrow$ `ReservationReleased`).
4. **Identificação dos gargalos arquiteturais da abordagem síncrona** (acoplamento temporal ao gateway de pagamentos, saturação do pool de conexões do banco e *Falso Esgotamento Temporário* durante retenção de reservas).

---

## 2. Ambiente e Metodologia de Execução

| Componente | Configuração no Teste |
| :--- | :--- |
| **Banco de Dados** | `postgres:16-alpine` em contêiner Docker (`max_connections = 100` padrão) |
| **Store.API** | .NET 10 Minimal API + Dapper + Npgsql (`http://localhost:5001`) |
| **PaymentGateway.API** | .NET 10 Minimal API (`http://localhost:5002`) com latência simulada de rede/autorizadora de **`150 ms`** (`Simulator:DelayMs = 150`) |
| **Executor de Carga** | Runner concorrente em .NET 10 (`HttpClient` sobre sockets TCP reais + auditoria SQL direta via Npgsql/Dapper após cada bateria) |
| **Volume Total Executado** | **1.280 requisições HTTP** divididas em 4 cenários após *warmup* de conexões |

---

## 3. Resumo Executivo dos Resultados

| Cenário | Requisições | VUs (Concorrência) | Duração Total | Throughput (RPS) | `p50` (ms) | `p90` (ms) | `p95` (ms) | `p99` (ms) | Invariante `RN01` |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **1. Leitura Intensiva (`GET /api/catalog`)** | 500 | 50 | 896,42 ms | **557,77 req/s** *(pico 947,58)* | 40,66 | 193,51 | 454,94 | 533,30 | ✅ Íntegro |
| **2. Flash Sale (`POST /api/checkout` — 200x10)** | 200 | 200 | 1.338,94 ms | **149,37 req/s** | 499,35 | 939,78 | 1.178,47 | 1.262,77 | ✅ Íntegro (`0` overselling) |
| **3. Compensação `RN06` (Falhas de Pagamento)** | 60 (+20) | 60 | 810,03 ms | **74,07 req/s** | 461,08 | 575,86 | 641,59 | 698,86 | ✅ Íntegro |
| **4. Carga Mista (80% Catálogo / 20% Checkout)** | 500 | 40 | 965,88 ms | **517,66 req/s** | 6,78 | 216,14 | 391,71 | 721,90 | ✅ Íntegro |

---

## 4. Análise Detalhada por Cenário

### 4.1. Cenário 1 — Consulta Concorrente ao Catálogo (`GET /api/catalog`)
Simula 50 usuários simultâneos consultando repetidamente o catálogo (`500 requisições` totais).

- **Status HTTP:** `100%` `200 OK` (`500/500`).
- **Curva de Latência:**
  - `Min`: `2,55 ms` | `Mediana (p50)`: `40,66 ms` | `Média`: `85,66 ms`
  - `p90`: `193,51 ms` | `p95`: `454,94 ms` | `p99`: `533,30 ms` | `Max`: `643,00 ms`
- **Diagnóstico Técnico:** Na Fatia 1 não há cache em memória/distribuído (como Redis). Cada chamada a `GET /api/catalog` abre uma conexão do pool Npgsql e executa `SELECT ... FROM products ORDER BY name ASC`. Até `p50` a resposta permanece abaixo de `41 ms`, mas a cauda (`p95`/`p99`) sobe para `450–530 ms` devido à disputa pelo pool de conexões do PostgreSQL.

---

### 4.2. Cenário 2 — Disputa Extrema por Estoque Escasso (*Flash Sale / Thundering Herd*)
Simula o lançamento de um microlote raro com apenas **`10 unidades`** (`initial_stock = 10`) disputado simultaneamente por **`200 compradores`** disparados no exato mesmo milissegundo ($t = 0$).

#### Distribuição de Respostas e Latências Segregadas

| Desfecho | Status HTTP | Quantidade | `Min` (ms) | `p50` (ms) | `Média` (ms) | `p90` (ms) | `p95` (ms) | `p99` (ms) | `Max` (ms) |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **`CONFIRMED` (Compra Aprovada)** | `200 OK` | **10** *(5,0%)* | 1.177,42 | **1.178,25** | 1.210,63 | 1.263,56 | 1.267,52 | 1.270,68 | 1.271,47 |
| **`OUT_OF_STOCK` (Estoque Esgotado)** | `422` | **189** *(94,5%)* | 411,12 | **488,92** | 588,14 | 888,26 | 931,42 | 1.206,53 | 1.290,54 |
| **Saturação de Conexão (Pool/DB)** | `500` | **1** *(0,5%)* | — | — | — | — | — | — | — |

#### Auditoria Direta no Banco de Dados (Pós-Teste)
- `initial_stock`: **`10`**
- `final_stock` (`products.stock_quantity`): **`0`** *(nunca negativo)*
- Pedidos com `status = 'Confirmed'`: **`10`**
- Unidades vendidas além do estoque (*Overselling*): **`0`**
- **Invariante `RN01`:** **`VÁLIDO (10 - 0 == 10)`**

#### Achados Arquiteturais do Cenário 2
1. **Confiabilidade Absoluta do `UPDATE` Condicional (`RN01`):** Mesmo sob ataque simultâneo de 200 threads na mesma tupla da tabela `products`, o bloqueio de linha nativo do PostgreSQL serializou as atualizações de `stock_quantity > 0` com precisão cirúrgica: exatamente 10 compradores decrementaram o estoque e 189 receberam `OUT_OF_STOCK`.
2. **Saturação do Pool de Conexões (`0,5%` HTTP 500):** Quando 200 requisições síncronas atingem a API instantaneamente, elas disputam o limite padrão de `100` conexões do pool Npgsql / PostgreSQL (`max_connections = 100`), ocasionando 1 falha por exaustão de conexão. Isso evidencia na prática a necessidade de **desacoplamento por fila assíncrona** ou controle de admissão sob picos extremos.

---

### 4.3. Cenário 3 — Falhas de Pagamento sob Concorrência e Compensação (`RN06`)
Avalia um lote de **`15 unidades`** disputado por **`60 compradores concorrentes`**, incluindo compradores cujo pagamento é determinísticamente recusado pelo gateway (`recusa+...@example.com.br`).

- **Resultados Observados:**
  - **5 pedidos** reservaram estoque com sucesso (`StockReserved`), invocaram o `PaymentGateway.API` síncrono (`150 ms`), receberam recusa de autorização (`PAYMENT_REJECTED`, latência `p50 = 555,93 ms` / `p95 = 626,65 ms`), transitaram para `PaymentFailed` $\rightarrow$ `ReservationReleased` e **devolveram imediatamente as 5 unidades ao estoque** (`ReleaseStockAsync`).
  - As **5 unidades devolvidas** pela compensação foram prontamente adquiridas pelos compradores legítimos concorrentes, encerrando a bateria com:
    - `ConfirmedOrdersInDb = 15`
    - `ReservationReleasedInDb = 5`
    - `FinalStock = 0`
    - **Invariante `RN01`:** **`VÁLIDO (15 - 0 == 15)`**.

---

### 4.4. Cenário 4 — Carga Mista Sustentada (80% Catálogo / 20% Checkout) e o Fenômeno de *Retenção Temporária de Estoque*
Simula o tráfego realista de um *drop* de cafés especiais com **`500 requisições`** (`400` leituras de catálogo `GET /api/catalog` e `100` tentativas de compra `POST /api/checkout`, sendo `10` com falha de pagamento) distribuídas em **40 VUs concorrentes** sobre um lote de **`40 unidades`**.

#### Comparativo de Latência por Tipo de Operação

```mermaid
xychart-beta
    title "Latência por Operação no Cenário 4 (em ms)"
    x-axis ["GET /api/catalog", "Checkout OUT_OF_STOCK", "Checkout CONFIRMED"]
    y-axis "Latência (ms)" 0 --> 750
    bar [5.52, 64.51, 264.07]
    bar [50.64, 662.68, 607.90]
```
*(Barra 1: Mediana `p50` | Barra 2: Percentil `p95`)*

| Operação | Amostras | `Min` (ms) | `p50` (ms) | `Média` (ms) | `p90` (ms) | `p95` (ms) | `p99` (ms) |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **`GET /api/catalog`** | 400 | 1,45 | **5,52** | 11,10 | 26,98 | 50,64 | 70,47 |
| **`POST /api/checkout` (`OUT_OF_STOCK`)** | 52 | 5,26 | **64,51** | 140,15 | 386,89 | 662,68 | 727,24 |
| **`POST /api/checkout` (`CONFIRMED`)** | 38 | 183,21 | **264,07** | 320,76 | 483,87 | 607,90 | 654,52 |
| **`POST /api/checkout` (`PAYMENT_REJECTED`)** | 10 | — | — | — | — | — | — |

#### Descoberta Crítica: *Efeito de Retenção Temporária de Estoque ("Ghost Reservation Hold")*
A auditoria do banco de dados ao final do Cenário 4 revelou um comportamento fundamental de sistemas síncronos de reserva:
- **Estoque Inicial:** `40 unidades`
- **Pedidos `Confirmed`:** `38 pedidos`
- **Pedidos `ReservationReleased` (pagamento recusado):** `10 pedidos`
- **Respostas `OUT_OF_STOCK` entregues a clientes:** `52 respostas`
- **Estoque Final Remanescente (`FinalStock`):** **`2 unidades disponíveis`** (`40 - 2 == 38 Confirmed` $\rightarrow$ **Invariante `RN01` 100% preservado**).

> [!IMPORTANT]
> **Por que restaram 2 unidades no estoque se 52 compradores receberam `OUT_OF_STOCK`?**
> Enquanto os últimos 2 compradores com cartão inválido estavam aguardando os `150 ms` da chamada HTTP síncrona ao `PaymentGateway.API`, aquelas 2 unidades já haviam sido decrementadas de `products.stock_quantity`. Durante essa janela de `150 ms`, os demais compradores da rajada consultaram o banco, encontraram `stock_quantity = 0` e receberam `OUT_OF_STOCK` imediatamente. Poucos milissegundos depois, o gateway recusou o pagamento daquelas 2 compras e a compensação `RN06` devolveu as 2 unidades ao estoque.

---

## 5. Marco 1 Oficial (`grafana/k6`) — 2.000 Compradores Disputando 500 Unidades (Fatia 2)

Em cumprimento às **Semanas 4 e 5 do Cronograma (Fatia 2 — Marco 1)** e à especificação das Seções 1, 2.2 e 11.2 da proposta, o sistema recebeu:
1. **Instrumentação Básica (`StoreMetricsTracker` + `CorrelationIdMiddleware` + `/api/diagnostics/*`)** e ajuste do pool de conexões (`max_connections=300` no PostgreSQL 16 e `Maximum Pool Size=250` no Npgsql).
2. **Scripts Executáveis `k6` (`tests/k6/flash-sale-marco1.js`, `catalog-rnf02.js` e `compensation-rn06.js`)** executados via `grafana/k6:latest`.

### Resultados Medidos pelo `k6` no Cenário Canônico (2.000 Compradores vs. 500 Unidades)

| Indicador / Métrica (`k6`) | Resultado Obtido | Critério da Proposta | Status |
| :--- | :---: | :--- | :---: |
| **Total de Requisições de Compra (`iterations`)** | `2.000` (`200 VUs` simultâneos) | Demanda = $4\times$ o estoque (`RNF05`) | ✅ |
| **Checks Automatizados do `k6` (`checks_succeeded`)** | **`100,00%` (`4.005 / 4.005`)** | Todos os checks de contrato, correlação e banco | ✅ |
| **Estoque Inicial Cadastrado (`initialStockReference`)** | `500 unidades` | Lote exclusivo preparado no `setup()` | ✅ |
| **Pedidos Confirmados no Banco (`confirmedOrders`)** | **`500 pedidos`** (`37,80/s`) | Totalidade do estoque vendida (`RNF05`) | ✅ |
| **Respostas de Esgotamento (`checkout_out_of_stock_total`)** | **`1.500 respostas`** (`113,41/s`) | Resposta específica `422 OUT_OF_STOCK` (`RF02`) | ✅ |
| **Estoque Final no PostgreSQL (`currentStock`)** | **`0 unidades`** | Nunca negativo (`RN01`) | ✅ |
| **Vendas Acima do Estoque (`oversoldUnits`)** | **`0 unidades`** | Invariante preservada sem exceção (`RNF04`) | ✅ |
| **Taxa de Erro de Servidor (`checkout_server_error_rate`)** | **`0,00%` (`0 / 2.000`)** | Abaixo de `0,1%` no pico de carga (`RNF08`) | ✅ |
| **Vazão Sustentada no Pico (`http_reqs`)** | **`151,36 req/s`** (em `13,2 s`) | Base de comparação transacional | Baseline |
| **Latência Global (`http_req_duration`)** | `med = 441,85 ms` \| `p90 = 5,28 s` \| **`p95 = 5,49 s`** | Alvo final `RNF01`: `p95 <= 300 ms` | ⚠️ Motivador Fatia 3 |
| **Latência `CONFIRMED` (`checkout_confirmed_duration_ms`)** | `med = 2,89 s` \| `p90 = 5,68 s` \| **`p95 = 5,85 s`** | Acoplamento síncrono ao gateway (`150 ms`) | ⚠️ Motivador Fatia 3 |
| **Latência `OUT_OF_STOCK` (`checkout_out_of_stock_duration_ms`)** | `med = 223,38 ms` \| `p90 = 1,56 s` \| **`p95 = 3,29 s`** | Contenção de lock na tupla de `products` | Baseline |

---

## 6. Conclusões e Fundamentação Empírica para a Fatia 3 (Marco 2)

1. **Sucesso Funcional, Matemático e de Confiabilidade (`RN01`, `RNF04`, `RNF05`, `RNF08`):**
   - Com o ajuste de pool de conexões da Fatia 2, a estratégia transacional no PostgreSQL suportou **2.000 compradores simultâneos disputando 500 unidades** com **taxa de erro de servidor de `0,00%`**, vendendo exatamente `500` unidades e rejeitando `1.500` com `OUT_OF_STOCK`, mantendo o invariante `RN01` intacto em 100% das execuções.
2. **Demonstração Quantitativa do Gargalo Síncrono (Base do Marco 1):**
   - Embora correta do ponto de vista de integridade de dados, a estratégia síncrona transacional apresentou **`p95 = 5,49 s` global** (e **`p95 = 5,85 s`** para os compradores confirmados), muito acima do requisito `RNF01` (`p95 <= 300 ms`).
   - Essa medição estabelece o **Marco 1** e comprova numericamente por que a **Fatia 3** precisa substituir o processamento síncrono no endpoint de checkout pelo **recebimento assíncrono imediato com Transactional Outbox e fila particionada no RabbitMQ**.
