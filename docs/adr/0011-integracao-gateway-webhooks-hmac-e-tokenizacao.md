# ADR 0011 — Integração Completa com Gateway Externo: Três Meios de Pagamento, Tokenização e Webhooks Autenticados por HMAC-SHA256 (Fatia 4 — Marco 3)

- **Status:** Aceito
- **Data:** 2026-11-28
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 4 (Semana 10) — Implementação de `OE3`, `RF03`, `RNF15` e `RNF16`.

---

## 1. Contexto e Problema

Na integração real com adquirentes de pagamento:
1. O sistema deve suportar múltiplos meios de pagamento (`Card`, `Pix`, `Boleto` — `RF03`) sem jamais persistir dados sensíveis de cartão (`RNF16`);
2. O resultado final de uma cobrança pode chegar de forma assíncrona via notificação externa (*Webhook*), que está exposta na borda HTTP e precisa ser protegida contra falsificação de autoria, ataques de reapresentação (*Replay Attack*), entregas duplicadas e eventos fora de ordem (`RF03`, `RNF15`, `RN05`, `RNF06`);
3. Novas tentativas (*Retries*) da loja contra o gateway não podem gerar cobrança duplicada no cliente (`RF03`).

---

## 2. Decisões Arquiteturais Adotadas

### 2.1. Tokenização Estrita no Domínio (`RNF16`)
- A entidade `Order` e o helper `PaymentMethodExtensions.SanitizeToken` garantem que apenas tokens opacos fornecidos pelo gateway (`tok_card_...`, `tok_pix_...`, `tok_boleto_...`) sejam persistidos na coluna `payment_token`. Qualquer valor bruto enviado acidentalmente é convertido/mascarado antes da persistência.

### 2.2. Autenticação Criptográfica HMAC-SHA256 e Janela Anti-Replay (`RNF15`)
- O endpoint `POST /api/webhooks/payment` exige os cabeçalhos `X-Webhook-Signature` e `X-Webhook-Timestamp`.
- O `WebhookSignatureValidator` recalcula `HMAC-SHA256(secret, "{timestamp}.{rawJsonBody}")` e compara em tempo constante (`CryptographicOperations.FixedTimeEquals`), rejeitando com `401 Unauthorized` qualquer adulteração ou timestamp com defasagem superior a $\pm 300\text{ segundos}$.

### 2.3. Idempotência Dupla e Proteção contra Eventos Fora de Ordem (`RF03`, `RN05`, `RNF06`)
- Nas chamadas de saída para o gateway, o `HttpPaymentGatewayClient` envia `Idempotency-Key: pay-order-{OrderId}`, e o `PaymentGateway.API` armazena o desfecho por chave para que *retries* nunca cobrem duas vezes.
- Na recepção de Webhooks (`OrderRepository.TryApplyPaymentWebhookAtomicAsync`), o `NotificationId` é gravado atomicamente na tabela `processed_messages` (`ON CONFLICT DO NOTHING`) sob `SELECT ... FOR UPDATE` do pedido, descartando notificações duplicadas ou que cheguem após a reserva já ter expirado (`ReservationReleased`).

---

## 3. Alternativas Consideradas

| Alternativa | Prós | Contras | Decisão |
| :--- | :--- | :--- | :--- |
| **A. Autenticação de Webhook apenas por Token Estático no Header (`X-Api-Key`)** | Implementação trivial. | Vulnerável a adulteração de payload em trânsito e a ataques de *Replay* caso uma requisição seja interceptada. | Rejeitada |
| **B. Assinatura `HMAC-SHA256` sobre `timestamp.payload` + Janela de Tolerância + Deduplicação SQL** | Autentica a integridade de cada byte do payload e bloqueia reapresentação fora da janela temporal (`RNF15`). | Exige leitura do corpo bruto e cálculo criptográfico. | **Adotada** |
