# Relatório de Validação — Fatia 4 (Semanas 10 e 11 — Marco 3)

- **Projeto:** Plataforma de Venda com Estoque Escasso — Cafés Especiais
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Data:** 2026-11-28
- **Escopo:** Entrega e verificação determinística do **Marco 3 (Sete Modos de Falha Tratados e Verificados)** contemplando os objetivos **`OE3`** e **`OE4`** e os requisitos **`RF03`**, **`RF04`**, **`RN02`**, **`RN05`**, **`RN06`**, **`RNF09`**, **`RNF10`**, **`RNF11`**, **`RNF15`** e **`RNF16`**.

---

## 1. Os 7 Modos de Falha Verificados no Marco 3 (`Marco3FailureModesTests.cs`)

| # | Modo de Falha / Cenário Adverso | Requisitos | Tratamento Arquitetural Implementado | Status |
| :---: | :--- | :---: | :--- | :---: |
| **1** | **Recusa pelo Emissor + Tokenização nos 3 Meios (`Card`, `Pix`, `Boleto`)** | `RF03`, `RNF16`, `RN06` | `PaymentMethodExtensions.SanitizeToken` impede persistência de PAN bruto; em caso de recusa, a CTE condicional devolve `+1` ao estoque e transita para `ReservationReleased`. | ✅ **Verificado** |
| **2** | **Timeout / Falha Transitória na Chamada ao Gateway** | `OE3`, `RF03` | `HttpPaymentGatewayClient` executa *Retry* automático enviando `Idempotency-Key: pay-order-{OrderId}`, e o `PaymentGateway.API` deduplica a operação sem cobrar duas vezes. | ✅ **Verificado** |
| **3** | **Indisponibilidade do Gateway (`503`) + Abertura do Disjuntor (*Circuit Breaker*)** | `RNF09`, `RNF10` | `PaymentGatewayCircuitBreaker` abre após atingir o limiar de falhas consecutivas, suprime novas chamadas (`SuppressedCallsCount`), mantém o checkout respondendo `202 Accepted` com reservas em aguardo (`StockReserved`) e reabre gradualmente (`HalfOpen` $\rightarrow$ `Closed`). | ✅ **Verificado** |
| **4** | **Webhook com Assinatura Criptográfica Inválida ou *Replay Attack*** | `RF03`, `RNF15` | `WebhookSignatureValidator` valida `HMAC-SHA256` em tempo constante (`FixedTimeEquals`) e bloqueia timestamps fora da janela de tolerância de $\pm 300\text{s}$ com `401 Unauthorized`. | ✅ **Verificado** |
| **5** | **Entrega Duplicada de Notificação Assíncrona (Webhook)** | `RF03`, `RNF06` | `TryApplyPaymentWebhookAtomicAsync` grava `NotificationId` em `processed_messages` (`ON CONFLICT DO NOTHING`) sob lock transacional do pedido, retornando `DuplicateIgnored` na reentrega. | ✅ **Verificado** |
| **6** | **Notificação Fora de Ordem / Atrasada Após Expiração da Reserva** | `RF03`, `RN05` | Quando um webhook de aprovação chega depois que a reserva já expirou (`ReservationReleased`), o evento é descartado (`OutOfOrderOrStaleDiscarded`) sem alterar o estoque ou reabrir o pedido. | ✅ **Verificado** |
| **7** | **Expiração de Reserva (`RN02`) + Mensagem Venenosa na *Dead-Letter Queue*** | `OE4`, `RF04`, `RN02`, `RNF11` | `ReservationExpirationWorker` libera reservas vencidas via CTE condicional atômica (`WHERE status = 'StockReserved'`), devolve `+1` ao estoque uma única vez e cancela a cobrança no gateway; mensagens irrecuperáveis vão para `dead_letter_messages` com causa e exceção classificadas. | ✅ **Verificado** |

---

## 2. Resultados da Suíte Automatizada (`dotnet test`)

- **`Store.Domain.Tests`:** `36 / 36` aprovados (`0` falhas)
- **`Store.IntegrationTests`:** `19 / 19` aprovados (`0` falhas)
- **Total:** **`55 / 55` testes automatizados aprovados** (`100%`).
