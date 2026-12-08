# ADR 0007: Testes de Integração com Testcontainers e Verificação da Invariante de Estoque (RN01, RF01, RF02, RN06)

* **Status:** Aceito
* **Data:** 2026-10-18
* **Autor:** Saul Santos / Equipe de Integração de Sistemas

---

## Contexto

A Fatia 1 implementa o fluxo vertical completo de ponta a ponta: Catálogo $\rightarrow$ Checkout Síncrono com Reserva Condicional $\rightarrow$ Simulador de Gateway $\rightarrow$ Confirmação / Compensação de Estoque.
Para assegurar a confiabilidade arquitetural exigida pela proposta acadêmica, os testes não podem se limitar a testes unitários em memória:
1. A reserva atômica condicional (`UPDATE products SET stock_quantity = stock_quantity - 1 WHERE id = @Id AND stock_quantity > 0`) depende de semânticas reais de concorrência e transação do motor PostgreSQL 16.
2. A invariante de estoque (**RN01**) determina que a soma de unidades reservadas e vendidas nunca excede o estoque cadastrado e que o estoque disponível jamais assume valores negativos.
3. É imperativo comprovar a compensação transacional (**RN06**) em caso de recusa de pagamento, bem como o retorno de erro tipado específico de esgotamento (`OUT_OF_STOCK`, **RF02**), sem depender de um banco pré-configurado externamente ou compartilhado entre ambientes de desenvolvimento.

---

## Decisão

1. **Testcontainers com PostgreSQL 16 Real (`Testcontainers.PostgreSql`)**:
   - Criação de contêiner descartável e isolado com imagem oficial `postgres:16`, gerenciado pelo ciclo de vida `IAsyncLifetime` da classe fixture `StoreApiFactory`.
   - Execução automática do script DDL e seed inicial dos 3 cafés especiais na inicialização do contêiner.

2. **In-Memory Web Application Factory (`Microsoft.AspNetCore.Mvc.Testing`)**:
   - Inicialização in-process da aplicação `Store.API` via `WebApplicationFactory<Program>`, substituindo a injeção de dependência de `IDbConnectionFactory` para apontar dinamicamente para a string de conexão temporária fornecida pelo contêiner do Testcontainers.

3. **Simulador de Gateway Interceptador via `HttpMessageHandler` (`SimulatedPaymentGatewayHandler`)**:
   - O client `HttpPaymentGatewayClient` foi exercitado em sua totalidade (serialização JSON, envio HTTP, validação de status code e desserialização), porém interceptado por um `HttpMessageHandler` em memória que aplica as mesmas regras determinísticas do `PaymentGateway.API` (recusa disparada por palavras-chave como `recusa`, `rejeit` ou `fail`).
   - Evita acoplamento a portas de rede de host (ex.: 5002) ou necessidade de orquestração externa durante o comando `dotnet test`.

4. **Validação Profunda da Invariante de Estoque (RN01)**:
   - Implementado teste analítico (`StockInvariantTests`) que executa um mix coordenado de operações de checkout (compras aprovadas, tentativas de compra esgotada, compras recusadas e requests inválidas) e em seguida executa consulta analítica agregada com `GROUP BY` no PostgreSQL:
     $$\text{Estoque Remanescente} + \text{Pedidos Confirmados} == \text{Estoque Inicial Cadastrado}$$
     $$\text{Estoque Remanescente} \ge 0$$
     $$\text{Pedidos Cancelados por Recusa} == \text{Estoque Compensado/Liberado}$$

---

## Alternativas Consideradas

1. **Banco em Memória (SQLite in-memory ou EF Core InMemory)**:
   - *Por que não:* Não suporta as cláusulas condicionais atômicas nem as funções nativas de concorrência do PostgreSQL (`gen_random_uuid()`, tipos `TIMESTAMPTZ`, regras estritas de lock de linha). O teste passaria falsamente ou exigiria código condicional espúrio na aplicação.
2. **PostgreSQL Fixo Local / Pré-existente via Docker Compose**:
   - *Por que não:* Criaria dependência de estado compartilhado entre desenvolvedores e pipelines de CI/CD. Testes poderiam falhar por dados residuais de execuções anteriores ou requerer limpeza manual prévia. O Testcontainers garante reprodutibilidade hermética (cada execução inicia um ambiente limpo e descarta o container ao final).
3. **Mocking de Interfaces de Repositório (`Moq` / `NSubstitute`)**:
   - *Por que não:* Mockar o repositório validaria apenas o controller/endpoint, mas não a integridade das instruções SQL nem a preservação da invariante física no banco de dados.

---

## Consequências

### Positivas
- **Fidelidade de Produção**: Os testes de integração exercitam as queries SQL reais via Dapper contra o motor oficial do PostgreSQL 16.
- **Hermeticidade Total**: Não há dependência de serviços externos rodando previamente no computador. A suíte roda diretamente com `dotnet test`.
- **Certificação da Invariante (RN01)**: Validação matemática formal de que nenhum cenário (esgotamento, recusa de pagamento, entradas anômalas) corrompe o saldo de estoque.

### Negativas / Trade-offs
- **Dependência do Docker Engine**: O ambiente local ou de CI precisa do Docker Desktop ou dockerd em execução para que o Testcontainers consiga instanciar os contêineres.
