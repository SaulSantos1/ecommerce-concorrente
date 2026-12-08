# Plataforma de Venda com Estoque Escasso — Entrega Completa (Fatias 1 a 6 · Marcos 1 a 4)

Projeto acadêmico de **Integração de Sistemas** que implementa uma plataforma de vendas de **Cafés Especiais de Microlotes Limitados** sob restrição estrita de estoque escasso.

> **Escopo completo implementado (Semanas 1 a 16 — Fatias 1 a 6 / Marcos 1 a 4):**
> - **Fatia 1 e Fatia 2 (Marco 1 — Estratégia 1):** Checkout síncrono transacional (`POST /api/checkout/sync`), Reserva Condicional Atômica no PostgreSQL (`RN01`), Máquina de Estados (`RN04`), Compensação (`RN06`), Instrumentação e Bateria `k6` (`flash-sale-marco1.js`).
> - **Fatia 3 (Marco 2 — Estratégia 2):** Checkout assíncrono (`POST /api/checkout/async` $\rightarrow$ `202 Accepted` + polling em `GET /api/orders/{id}`), Padrão **Transactional Outbox** (`OE2`, `RNF07`), **Mensageria Particionada por Produto** no RabbitMQ (`OE1`), **Idempotência de Ponta a Ponta** (`RN07`, `RNF06`), **Controle de Versão de Agregado** (`RN05`) e Comparativo Quantitativo Experimental (`flash-sale-marco2-async.js` — redução de `95,0%` no `p95`: de `5.490 ms` para `275,90 ms`).
> - **Fatia 4 (Marco 3):** Integração completa com Gateway (`Card`, `Pix`, `Boleto` com tokenização — `RF03`, `RNF16`), Webhook assíncrono autenticado por `HMAC-SHA256` e proteção anti-*replay* (`RNF15`), Saga de expiração e compensação condicional de reservas (`OE4`, `RF04`, `RN02`), Disjuntor (*Circuit Breaker* — `RNF09`, `RNF10`), *Dead-Letter Queue* (`RNF11`) e verificação dos **7 modos de falha**.
> - **Fatia 5:** Conciliação diária por transferência de arquivo CSV (ETL) classificando as **5 categorias do `RF05`** sem alteração automática de estado (`RN08`) e com interface web (`/reconciliation`).
> - **Fatia 6 (Marco 4):** Escalabilidade horizontal com múltiplas instâncias e regimes de coordenação (`FOR UPDATE SKIP LOCKED`, `x-single-active-consumer`, `pg_try_advisory_lock` e Redis — `OE6`, `RNF12`), *Rate Limiting* no checkout (`RNF17`), propagação de `X-Correlation-Id` através da fila (`RNF13`) e métricas Prometheus `GET /metrics` (`RNF14`).

---

## 1. Arquitetura da Fatia 1

```mermaid
flowchart LR
    User(["Comprador (Browser)"])
    Web["Next.js 16 Web App\n(Porta 3000)\n/ e /checkout"]
    StoreAPI["Store.API (.NET 10)\n(Porta 5001)\nCatálogo & Checkout"]
    PG[("PostgreSQL 16\n(Porta 5432)\nproducts & orders")]
    Gateway["PaymentGateway.API (.NET 10)\n(Porta 5002)\nSimulador Síncrono"]

    User -->|HTTP / Polling 3s| Web
    Web -->|GET /api/catalog\nPOST /api/checkout| StoreAPI
    StoreAPI -->|Reserva Condicional SQL\n& Persistência Dapper| PG
    StoreAPI -->|POST /api/payments/charge| Gateway
```

### Componentes e Portas

| Serviço | Tecnologia | Porta Host | Responsabilidade |
| :--- | :--- | :---: | :--- |
| **`store-web`** | Next.js 16 (App Router) + Tailwind CSS v4 | `3000` | Vitrine de microlotes em tempo real, modal de compra rápida e página dedicada `/checkout` (pronta para `secure.[url]`). |
| **`store-api`** | ASP.NET Core Minimal API (.NET 10) + Dapper | `5001` | Consulta de catálogo (`RF01`), orquestração de checkout síncrono (`RF02`), reserva condicional atômica e máquina de estados (`RN04`). |
| **`payment-gateway`** | ASP.NET Core Minimal API (.NET 10) | `5002` | Simulador determinístico de autorização de pagamento com regras explícitas de aprovação e recusa. |
| **`store-postgres`** | PostgreSQL 16 Alpine | `5432` | Armazenamento relacional transacional (`products`, `orders`, `outbox_messages`, `idempotency_keys`, `processed_messages`). |
| **`store-rabbitmq`** | RabbitMQ 3.13 Management Alpine | `5672` / `15672` | Broker AMQP com exchange `store.orders.partitioned` e 4 filas particionadas (`store.orders.reservation.p0..p3`, `x-single-active-consumer = true`). |

---

## 2. Invariante de Estoque e Máquina de Estados

### Invariante Fundamental (`RN01`)
Para qualquer produto $p$ do catálogo, em qualquer instante do tempo:

$$\text{stock\_quantity}(p) \ge 0 \quad \land \quad \text{initial\_stock}(p) - \text{stock\_quantity}(p) = \text{Confirmed}(p) + \text{StockReserved\_Ativos}(p)$$

A reserva de 1 unidade (`RN03`) é executada diretamente no PostgreSQL por meio de comando condicional atômico:

```sql
UPDATE products
SET stock_quantity = stock_quantity - 1,
    updated_at = NOW()
WHERE id = @ProductId
  AND stock_quantity > 0;
```

Se `affectedRows == 0`, nenhuma linha de pedido é confirmada e a API retorna imediatamente `409 Conflict` com código `OUT_OF_STOCK`.

### Máquina de Estados do Pedido (`RN04` e `RN06`)

```mermaid
stateDiagram-v2
    [*] --> Created : Create(productId, name, email, price)
    Created --> StockReserved : MarkStockReserved()
    StockReserved --> PaymentApproved : MarkPaymentApproved(txId)
    PaymentApproved --> Confirmed : Confirm()
    StockReserved --> PaymentFailed : MarkPaymentFailed(reason)
    PaymentFailed --> ReservationReleased : MarkReservationReleased()
    Confirmed --> [*]
    ReservationReleased --> [*]
```

- Transições fora do grafo acima disparam `DomainException` na entidade `Order`.
- Em caso de recusa do pagamento (`PaymentFailed`), o `Store.API` executa a compensação transacional incrementando `stock_quantity = stock_quantity + 1` e transitando o pedido para `ReservationReleased` (`RN06`).

---

## 3. Estrutura do Repositório

```text
├── docker-compose.yml                  # Subida completa da plataforma com 1 comando
├── PlataformaEstoqueEscasso.slnx       # Solution .NET 10
├── scripts/
│   └── db/init.sql                     # DDL (products, orders) + Seed dos 3 microlotes
├── src/
│   ├── Services/
│   │   ├── Store/
│   │   │   ├── Store.Domain/           # Entidades (Order, Product), OrderStatus, DomainException
│   │   │   ├── Store.Infrastructure/   # Repositórios Dapper e HttpPaymentGatewayClient
│   │   │   ├── Store.API/              # Endpoints Minimal API (/api/catalog, /api/checkout)
│   │   │   └── Dockerfile              # Build multi-stage .NET 10 da Store.API
│   │   └── PaymentGateway/
│   │       ├── PaymentGateway.API/     # Simulador síncrono (/api/payments/charge)
│   │       └── Dockerfile              # Build multi-stage .NET 10 do PaymentGateway.API
│   └── web/                            # Aplicação Next.js 16 (TypeScript + Tailwind v4)
│       ├── Dockerfile                  # Build standalone Node 20 Alpine
│       └── src/
│           ├── types/                  # Contratos tipados (catalog.ts, checkout.ts)
│           ├── services/               # Clientes HTTP isolados (api.ts, catalogService, checkoutService)
│           ├── hooks/                  # Hooks de estado (useCatalog, useCheckout)
│           ├── components/             # UI modular (layout/, catalog/, checkout/, ui/)
│           └── app/                    # Rotas App Router (/ e /checkout para secure.[url])
├── tests/
│   ├── Store.Domain.Tests/             # Testes de unidade (Domínio, CheckoutFlow, Simulador)
│   └── Store.IntegrationTests/         # Testes de integração reais com Testcontainers PostgreSQL 16
├── docs/
│   └── adr/                            # Architecture Decision Records (0001 a 0007)
└── referencia-visual-front/            # Somente referência visual estática (não faz parte do build)
```

> **Nota sobre `referencia-visual-front/`:** Esta pasta contém exclusivamente os protótipos visuais estáticos originais usados como referência estética para a construção de `src/web` e **não** faz parte do build nem da execução da solução.

---

## 4. Como Executar a Plataforma (Comando Único)

### Pré-requisitos
- **Docker** e **Docker Compose** instalados e em execução.

### Subindo todos os serviços com 1 comando

Na raiz do projeto, execute:

```bash
docker compose up --build
```

Após a inicialização dos contêineres:
- **Interface Web (Next.js):** [http://localhost:3000](http://localhost:3000)
- **Checkout Dedicado (`secure.[url]`):** [http://localhost:3000/checkout](http://localhost:3000/checkout)
- **Store API (Catálogo & Checkout):** [http://localhost:5001/api/catalog](http://localhost:5001/api/catalog)
- **Payment Gateway Simulator:** [http://localhost:5002/health](http://localhost:5002/health)

Para encerrar e remover os volumes (resetando o estoque inicial dos 3 microlotes):

```bash
docker compose down -v
```

---

## 5. Guia de Testes Manuais (UI ou cURL)

### Cenário 1 — Compra Aprovada (`CONFIRMED`)
Na interface web (`http://localhost:3000`), clique em **Reservar 1 Unidade** em qualquer microlote disponível (ex.: *Bourbon Amarelo — Serra do Caparaó*) e informe:
- **Nome:** `Saul Santos`
- **E-mail:** `saulmarinho@example.com.br`

Ou via terminal:
```bash
curl -X POST http://localhost:5001/api/checkout \
  -H "Content-Type: application/json" \
  -d '{
    "productId": "11111111-1111-1111-1111-111111111111",
    "customerName": "Saul Santos",
    "customerEmail": "saulmarinho@example.com.br"
  }'
```
**Resultado esperado:** HTTP `200 OK`, status `Confirmed`, código de transação `PG-APR-...` e decremento imediato de 1 unidade no catálogo.

### Cenário 2 — Pagamento Recusado e Devolução de Estoque (`PAYMENT_REJECTED` / `ReservationReleased`)
Informe a palavra `recusa`, `rejeit` ou `fail` no nome ou e-mail do comprador:
- **Nome:** `Saul Santos`
- **E-mail:** `recusa@example.com.br`

Ou via terminal:
```bash
curl -X POST http://localhost:5001/api/checkout \
  -H "Content-Type: application/json" \
  -d '{
    "productId": "11111111-1111-1111-1111-111111111111",
    "customerName": "Saul Santos",
    "customerEmail": "recusa@example.com.br"
  }'
```
**Resultado esperado:** HTTP `422 Unprocessable Entity` com código `PAYMENT_REJECTED`, pedido salvo com status `ReservationReleased` e **estoque automaticamente recomposto** no banco de dados.

### Cenário 3 — Estoque Esgotado (`OUT_OF_STOCK`)
O microlote *Geisha — Chapada Diamantina* (`33333333-3333-3333-3333-333333333333`) inicia com apenas **1 unidade**. Após realizar 1 compra aprovada nele, tente realizar uma segunda compra:

```bash
curl -X POST http://localhost:5001/api/checkout \
  -H "Content-Type: application/json" \
  -d '{
    "productId": "33333333-3333-3333-3333-333333333333",
    "customerName": "Saul Santos",
    "customerEmail": "saulmarinho@example.com.br"
  }'
```
**Resultado esperado:** HTTP `409 Conflict` com código `OUT_OF_STOCK` e estoque preservado em `0` (nunca negativo).

---

## 6. Como Executar a Suíte de Testes Automatizados

A solução conta com **61 testes automatizados** (`36` testes de unidade em `Store.Domain.Tests` + `25` testes de integração reais em `Store.IntegrationTests` com **Testcontainers PostgreSQL 16**, cobrindo todos os requisitos dos Marcos 1, 2, 3 e 4).

Com o Docker em execução na máquina, rode na raiz do repositório:

```bash
dotnet test PlataformaEstoqueEscasso.slnx
```

Para executar apenas os testes de unidade (sem necessidade de Docker):

```bash
dotnet test tests/Store.Domain.Tests/Store.Domain.Tests.csproj
```

Para executar apenas os testes de integração com Testcontainers:

```bash
dotnet test tests/Store.IntegrationTests/Store.IntegrationTests.csproj
```

---

## 7. Architecture Decision Records (ADRs) e Relatórios de Carga

Todas as decisões arquiteturais das Fatias 1 a 6 estão documentadas em `docs/adr/`:

1. [ADR 0001 — Estrutura da Solução e Armazenamento Relacional](docs/adr/0001-estrutura-da-solucao-e-armazenamento.md)
2. [ADR 0002 — Máquina de Estados do Pedido e Invariante de Estoque](docs/adr/0002-maquina-de-estados-do-pedido-e-invariante.md)
3. [ADR 0003 — Consulta de Catálogo e Disponibilidade em Tempo Real](docs/adr/0003-consulta-catalogo-e-disponibilidade.md)
4. [ADR 0004 — Checkout Síncrono com Reserva Condicional Atômica](docs/adr/0004-checkout-sincrono-com-reserva-condicional.md)
5. [ADR 0005 — Simulador de Gateway de Pagamentos Síncrono](docs/adr/0005-simulador-de-gateway-de-pagamentos.md)
6. [ADR 0006 — Interface Web em Next.js para Catálogo e Checkout Modular](docs/adr/0006-interface-web-nextjs-catalogo-e-checkout.md)
7. [ADR 0007 — Testes de Integração com Testcontainers e Validação de Invariante](docs/adr/0007-testes-de-integracao-com-testcontainers-e-validacao-de-invariante.md)
8. [ADR 0008 — Instrumentação Básica, Scripts k6 e Medição da Base de Comparação (Fatia 2 — Marco 1)](docs/adr/0008-instrumentacao-basica-k6-e-marco-1-estrategia-transacional.md)
9. [ADR 0009 — Mensageria Particionada por Produto, Transactional Outbox e Checkout Assíncrono (Fatia 3 — Marco 2)](docs/adr/0009-mensageria-particionada-transactional-outbox-e-checkout-assincrono.md)
10. [ADR 0010 — Idempotência de Ponta a Ponta, Versão de Agregado e Comparativo Marco 1 vs. Marco 2 (Fatia 3)](docs/adr/0010-idempotencia-ponta-a-ponta-e-comparativo-marco-2.md)
11. [ADR 0011 — Integração Completa com Gateway: 3 Meios de Pagamento, Tokenização e Webhooks HMAC-SHA256 (Fatia 4 — Marco 3)](docs/adr/0011-integracao-gateway-webhooks-hmac-e-tokenizacao.md)
12. [ADR 0012 — Expiração Condicional de Reservas (Saga), Disjuntor e Dead-Letter Queue (Fatia 4 — Marco 3)](docs/adr/0012-expiracao-reservas-disjuntor-dlq-e-marco-3.md)
13. [ADR 0013 — Conciliação Diária por Transferência de Arquivo (ETL) e Divergências RN08 (Fatia 5)](docs/adr/0013-conciliacao-diaria-por-arquivo-etl-e-divergencias.md)
14. [ADR 0014 — Escalabilidade Horizontal, Regimes de Coordenação e Rate Limiting (Fatia 6 — Marco 4)](docs/adr/0014-escalabilidade-horizontal-regimes-de-coordenacao-e-rate-limiting.md)
15. [ADR 0015 — Observabilidade de Ponta a Ponta, Propagação de Correlação e Prometheus (Fatia 6 — Marco 4)](docs/adr/0015-observabilidade-ponta-a-ponta-prometheus-e-marco-4.md)

### Relatórios Oficiais dos Marcos 1 a 4
- [Relatório de Teste de Carga e Desempenho — Fatias 1 e 2 (Marco 1)](docs/relatorio-teste-de-carga-fatia-1.md)
- [Relatório Comparativo de Desempenho e Consistência — Marco 1 vs. Marco 2 (Fatia 3)](docs/relatorio-comparativo-marco-2.md)
- [Relatório de Validação — Sete Modos de Falha (Fatia 4 — Marco 3)](docs/relatorio-marco-3-modos-de-falha.md)
- [Relatório Final Consolidado — Marcos 1 a 4 (Fatia 6 — Marco 4)](docs/relatorio-final-consolidado-marco-4.md)

Para executar a bateria oficial do **Marco 1 (`flash-sale-marco1.js`: 2.000 compradores disputando 500 unidades — Síncrono)** via Docker Compose:

```bash
docker compose --profile loadtest run --rm k6 run /scripts/flash-sale-marco1.js
```

Para executar a bateria oficial do **Marco 2 (`flash-sale-marco2-async.js`: 2.000 compradores disputando 500 unidades — Assíncrono Particionado + Outbox)** via Docker Compose:

```bash
docker compose --profile loadtest run --rm k6 run /scripts/flash-sale-marco2-async.js
```

---

## 8. Checklist de Critérios de Aceite da Fatia 1

- [x] **Catálogo (`RF01`):** Lista os 3 microlotes de café especial com estoque e disponibilidade (`isAvailable`) em tempo real.
- [x] **Compra de 1 unidade (`RF02` / `RN03`):** Checkout síncrono de 1 unidade por pedido com reserva condicional atômica no PostgreSQL (`UPDATE ... WHERE stock_quantity > 0`).
- [x] **Proteção contra ruptura (`OUT_OF_STOCK`):** Quando o estoque chega a zero, novas tentativas recebem `409 Conflict` (`OUT_OF_STOCK`) sem gerar pedido indevido.
- [x] **Invariante de Estoque (`RN01`):** `stock_quantity` nunca fica negativo nem diverge do total de pedidos `Confirmed`, mesmo sob concorrência.
- [x] **Máquina de Estados (`RN04`):** Transições válidas (`Created` $\rightarrow$ `StockReserved` $\rightarrow$ `PaymentApproved` $\rightarrow$ `Confirmed` e `StockReserved` $\rightarrow$ `PaymentFailed` $\rightarrow$ `ReservationReleased`) e bloqueio de transições inválidas via `DomainException`.
- [x] **Compensação por falha de pagamento (`RN06`):** Em caso de recusa do gateway, o pedido transita para `ReservationReleased` e a unidade reservada retorna imediatamente ao estoque.
- [x] **Interface Web Next.js:** Catálogo interativo, checkout em modal e rota dedicada `/checkout` pronta para subdomínio `secure.[url]`.
- [x] **Execução com comando único:** `docker compose up --build` sobe banco, APIs e front-end integrados.
- [x] **Testes Automatizados e ADRs:** 40 testes passando (`dotnet test`) e 7 ADRs documentados em `docs/adr/`.
