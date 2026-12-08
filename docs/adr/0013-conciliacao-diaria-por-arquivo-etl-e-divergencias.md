# ADR 0013 — Conciliação Diária por Transferência de Arquivo (ETL), Classificação nas 5 Categorias e Tratamento de Divergências sem Alteração Automática (Fatia 5)

- **Status:** Aceito
- **Data:** 2026-11-28
- **Autor:** Saul Santos (`saulmarinho@example.com.br`)
- **Contexto:** Fatia 5 (Semana 12) — Implementação de `OE5`, `RF05`, `RN08` e `RNF06`.

---

## 1. Contexto e Problema

Em sistemas integrados de comércio eletrônico com processamento assíncrono de pagamentos e notificações via Webhook, falhas residuais (como perda definitiva de conectividade do adquirente no envio do webhook, estornos manuais no adquirente ou divergências de tarifa/valor) só podem ser detectadas com 100% de certeza cruzando a base transacional própria da loja com o **arquivo diário de liquidação (*settlement file*)** gerado pelo gateway (`OE5` / `RF05`).

Além disso, duas regras críticas precisam ser respeitadas:
1. **`RN08`:** Divergências identificadas jamais podem alterar automaticamente o estado do pedido ou do estoque (evitando que um erro no arquivo externo corrompa a invariante `RN01`), devendo gerar **pendência explícita para tratamento**;
2. **`RF05` / `RNF06`:** O reprocessamento acidental do mesmo arquivo diário não pode duplicar registros ou pendências no banco de dados.

---

## 2. Decisões Arquiteturais Adotadas

### 2.1. Pipeline ETL Estruturado (`ReconciliationEtlService`)
- **Extração (*Extract*):** Leitura e parsing do arquivo CSV diário (`TransactionId,OrderId,PaymentMethod,Amount,Status,ProcessedAt`) exportado pelo `PaymentGateway.API` (`/api/payments/settlement-file`) em conjunto com a consulta aos pedidos da base `orders` no PostgreSQL.
- **Transformação (*Transform*):** União das chaves (`OrderId`) presentes no arquivo e na base própria, classificando cada registro em uma das **5 categorias do `RF05`**:
  1. `Matched` (*Conciliado*)
  2. `MissingInStore` (*Ausente na base*)
  3. `MissingInFile` (*Ausente no arquivo*)
  4. `AmountMismatch` (*Valor divergente*)
  5. `StatusMismatch` (*Situação divergente*)
- **Carga Idempotente (*Load*):** Cálculo do hash criptográfico `SHA-256` (`file_hash`) sobre o conteúdo normalizado do arquivo. A tabela `reconciliation_reports` possui restrição `UNIQUE (file_hash)`. Caso o mesmo arquivo seja submetido novamente, o `ReconciliationRepository` retorna o relatório já persistido (`IsIdempotentReplay = true`) sem inserir linhas duplicadas.

### 2.2. Isolamento Estrito da Regra `RN08`
- O `ReconciliationEtlService` possui acesso somente de leitura à tabela `orders` e jamais invoca métodos de transição de estado (`OrderRepository.UpdateAsync` ou `ProductRepository`). Toda divergência gera um `ReconciliationItem` com `IsDiscrepancy = true` e `TreatmentStatus = "PendingReview"`.
