# ADR 0001: Estrutura da Solução, Persistência e Orquestração Local

* **Status:** Aceito
* **Data:** 2026-09-27
* **Autor:** Saul Santos / Equipe de Integração de Sistemas

---

## Contexto

A proposta acadêmica define o desenvolvimento incremental de uma Plataforma de Venda com Estoque Escasso organizada em fatias verticais. A Fatia 1 tem como objetivo entregar o fluxo completo de compra síncrono (catálogo $\rightarrow$ checkout $\rightarrow$ gateway simulado $\rightarrow$ pedido confirmado).

Para iniciar o desenvolvimento com bases sólidas e aderentes aos requisitos (RF01, RF02, RNF18 e OE8), é necessário definir:
1. A organização dos projetos de software (.NET 10, Next.js, testes);
2. A tecnologia e o modelo de persistência relacional no PostgreSQL 16;
3. O mecanismo de acesso a dados na aplicação;
4. A estratégia de orquestração do ambiente local em comando único via contêineres.

---

## Decisão

1. **Separação de Projetos e Camadas**:
   - `src/Services/Store/Store.Domain`: biblioteca pura em .NET 10, sem dependências de frameworks web ou de banco. Contém entidades (`Product`, `Order`), enums (`OrderStatus`), regras da máquina de estados e validação da invariante.
   - `src/Services/Store/Store.Infrastructure`: implementação de persistência com PostgreSQL (`IDbConnectionFactory`, repositórios e consultas SQL).
   - `src/Services/Store/Store.API`: aplicação ASP.NET Core (.NET 10) expondo os endpoints públicos REST e coordenando o fluxo de checkout.
   - `src/Services/PaymentGateway/PaymentGateway.API`: serviço web independente (.NET 10) simulando o comportamento de adquirente externo.
   - `src/web`: aplicação Next.js com TypeScript e Tailwind CSS, estritamente desacoplada das regras de negócio.
   - `tests/Store.Domain.Tests`: testes de unidade sem I/O para validar a máquina de estados e invariantes.
   - `tests/Store.IntegrationTests`: testes de integração com `Testcontainers.PostgreSql` executados contra instância real do PostgreSQL.

2. **Banco de Dados Autoritativo**:
   - PostgreSQL 16 inicializado via script determinístico (`scripts/db/init.sql`) contendo as tabelas `products` e `orders`, e o seed inicial dos 3 produtos de cafés especiais definidos no catálogo (RF01).

3. **Mecanismo de Acesso a Dados**:
   - Utilização de `Npgsql` e `Dapper` (Micro-ORM). A escolha garante que a instrução atômica condicional de reserva de estoque (`UPDATE products SET stock_quantity = stock_quantity - 1 WHERE id = @id AND stock_quantity > 0`) seja expressa em SQL nativo e transparente.

4. **Orquestração Local**:
   - `docker-compose.yml` único contendo os 4 contêineres (`postgres`, `payment-gateway`, `store-api`, `web`), com *healthcheck* configurado no banco para garantir inicialização ordenada das dependências.

---

## Alternativas Consideradas

* **Abordagem de Projeto Único (Monólito sem separação de camadas)**:
  - *Vantagem*: Menor número de arquivos e projetos de início.
  - *Desvantagem*: Acoplamento prematuro entre regras de domínio, bibliotecas de terceiros e ASP.NET Core. Comprometeria o isolamento pedagógico do domínio e dificultaria a introdução das fatias futuras (mensageria, outbox, novas estratégias de concorrência).
  - *Motivo da rejeição*: Contraria o objetivo OE8 e a motivação formativa da proposta de estudar decisões arquiteturais limpas.

* **Uso de Entity Framework Core (EF Core) em vez de Dapper/Npgsql**:
  - *Vantagem*: Abstração de queries LINQ e sistema de migrações automáticas.
  - *Desvantagem*: Camada pesada de *Change Tracker* e complexidade para garantir a execução exata da query atômica condicional de decremento sem concorrência otimista indesejada ou overhead desnecessário para o cenário de contenção.
  - *Motivo da rejeição*: A proposta exige explicitamente o controle atômico no banco na Fatia 1. O Dapper oferece transparência cirúrgica do SQL executado.

* **Gateway Embutido na API da Loja (em memória)**:
  - *Vantagem*: Não exigiria criar um serviço web nem contêiner separado.
  - *Desvantagem*: Não exercitaria a integração síncrona HTTP entre processos independentes na rede (requisito fundamental de arquitetura de microserviços e OE3).
  - *Motivo da rejeição*: O gateway deve atuar como dependência externa via rede desde a Fatia 1 para que as falhas de rede e resiliência possam ser adicionadas progressivamente nas fatias 4 e 5.

---

## Consequências

* **Positivas**:
  - Domínio 100% testável em memória e isolado.
  - SQL visível e auditável diretamente no repositório.
  - Ambiente reproduzível por comando único (`docker compose up`) conforme RNF18.
  - Tipos e contratos claros para consumo pelo frontend.

* **Negativas / Trade-offs**:
  - Manutenção de múltiplos Dockerfiles e projetos .NET na solução.
  - As migrações de banco nesta fatia são mantidas via scripts SQL (`init.sql`) em vez de migrações automáticas de ORM.
