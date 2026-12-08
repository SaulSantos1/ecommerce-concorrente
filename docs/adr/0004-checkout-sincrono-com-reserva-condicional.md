# ADR 0004: Checkout Síncrono com Reserva Condicional e Compensação (RF02, RN01, RN06)

* **Status:** Aceito
* **Data:** 2026-09-27
* **Autor:** Saul Santos / Equipe de Integração de Sistemas

---

## Contexto

O requisito funcional **RF02** define o fluxo de checkout síncrono da Fatia 1:
1. O cliente submete a compra de 1 unidade de um café especial (**RN03**);
2. O sistema deve reservar o estoque garantindo que nenhuma reserva exceda a disponibilidade (**RN01**);
3. Se não houver estoque, deve retornar uma resposta específica de esgotamento, distinta de erros de processamento;
4. Se houver estoque, o adquirente/gateway deve ser consultado síncronamente;
5. Se aprovado, o pedido é confirmado; se recusado, a reserva deve ser liberada imediatamente (**RN06**).

---

## Decisão

1. **Reserva por Instrução Condicional Atômica**:
   - A reserva não realiza leitura prévia separada. Em vez disso, executa diretamente no PostgreSQL:
     ```sql
     UPDATE products
     SET stock_quantity = stock_quantity - 1,
         updated_at = NOW()
     WHERE id = @ProductId AND stock_quantity > 0;
     ```
   - O banco utiliza bloqueio exclusivo na linha (*row-level lock*) durante a execução do comando. Se `rows_affected == 0`, a tentativa falhou por esgotamento e a API responde imediatamente com HTTP 422 e código de erro `"OUT_OF_STOCK"`.

2. **Ciclo de Vida do Pedido com Compensação Desacoplada de Lock**:
   - A chamada ao gateway externo (`IPaymentGatewayClient`) ocorre **fora** de qualquer transação de banco de dados aberta.
   - Fluxo de Aprovação:
     `Created` $\rightarrow$ `StockReserved` $\rightarrow$ `PaymentApproved` $\rightarrow$ `Confirmed`.
   - Fluxo de Recusa/Compensação:
     Se o gateway recusar ou a rede falhar, o pedido transiciona:
     `StockReserved` $\rightarrow$ `PaymentFailed` $\rightarrow$ `ReservationReleased`, e uma ação de compensação explícita devolve a unidade ao estoque disponível:
     ```sql
     UPDATE products
     SET stock_quantity = stock_quantity + 1,
         updated_at = NOW()
     WHERE id = @ProductId;
     ```

3. **Porta e Adaptador de Integração Síncrona**:
   - Contrato `IPaymentGatewayClient` no `Store.Domain.Clients` e implementação `HttpPaymentGatewayClient` no `Store.Infrastructure.Clients` configurado via `HttpClient` com timeout definido de 5 segundos.

---

## Alternativas Consideradas

* **Transação Aberta durante a Chamada de Rede ao Gateway (Lock de Linha Persistente)**:
  - *Vantagem*: Em caso de falha de pagamento, um simples `ROLLBACK` desfaria o decremento do estoque sem necessidade de query de compensação.
  - *Desvantagem*: Padrão anti-arquitetural gravíssimo. Manter uma transação e lock de banco abertos enquanto aguarda I/O de rede em um serviço externo esgota rapidamente o *connection pool* do PostgreSQL sob carga, derrubando o sistema e bloqueando todos os outros clientes que tentam comprar o mesmo produto.
  - *Motivo da rejeição*: Conexões de banco de dados devem ser liberadas no menor tempo possível (ordem de microssegundos). Chamadas de rede externa jamais devem ocorrer dentro de blocos transacionais relacionais.

* **Padrão "Check-Then-Act" (SELECT do estoque seguido de UPDATE condicional)**:
  - *Vantagem*: Código simples em camadas tradicionais.
  - *Desvantagem*: Cria vulnerabilidade de corrida crítica (*Time-of-Check to Time-of-Use* - TOCTOU). Dois compradores simultâneos com estoque residual = 1 passariam pela leitura e executariam o decremento, resultando em venda duplicada (*overbooking*) e quebra da invariante RN01.
  - *Motivo da rejeição*: O predicado `AND stock_quantity > 0` embutido no próprio `UPDATE` é o único mecanismo atômico seguro na ausência de locks distribuídos.

---

## Consequências

* **Positivas**:
  - Garantia formal contra *overbooking*: `rows_affected` do PostgreSQL é o determinante atômico.
  - Isolamento de conexões de banco: a conexão é aberta, executa o decremento e fecha antes da chamada HTTP externa.
  - Respostas claras para o frontend: erro de esgotamento (`OUT_OF_STOCK`) claramente separado de recusa de pagamento (`PAYMENT_REJECTED`).
  - Totalmente aderente às regras RN01, RN02, RN03, RN04 e RN06.

* **Negativas / Trade-offs**:
  - Exige manutenção explícita do passo de compensação (`ReleaseStockAsync`) caso o pagamento seja recusado.
