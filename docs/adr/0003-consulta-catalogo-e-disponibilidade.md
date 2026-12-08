# ADR 0003: Consulta de Catálogo e Disponibilidade de Estoque (RF01)

* **Status:** Aceito
* **Data:** 2026-09-27
* **Autor:** Saul Santos / Equipe de Integração de Sistemas

---

## Contexto

O requisito funcional **RF01** estabelece que o sistema deve permitir a consulta dos produtos ofertados e da quantidade remanescente de cada um, refletindo o estoque efetivo.
Critérios de aceitação definidos:
1. A disponibilidade exibida deve refletir o estoque efetivo com defasagem mínima;
2. Produto sem disponibilidade deve ser apresentado como indisponível (`isAvailable: false`), impedindo o início da compra pela interface.

---

## Decisão

1. **Abstração por Repositório (`IProductRepository`)**:
   - Definida a interface no `Store.Domain` contendo os métodos `GetAllAsync` e `GetByIdAsync`.
   - Implementação no `Store.Infrastructure` utilizando `Dapper` executando projeção direta da tabela `products` ordenada por preço.

2. **Mapeamento de Nomenclatura Relacional**:
   - Configurado `DefaultTypeMap.MatchNamesWithUnderscores = true` no Dapper para traduzir colunas `snake_case` do PostgreSQL (`stock_quantity`, `image_url`) diretamente para as propriedades `PascalCase` da entidade de domínio, mantendo fidelidade às convenções de ambas as tecnologias sem anotações poluentes.

3. **DTO de Exposição Pública (`ProductResponse`)**:
   - Criação de DTO imutável (`record`) desacoplando o contrato da API HTTP da entidade de domínio interna.
   - O campo `IsAvailable` é calculado no endpoint como `StockQuantity > 0`, fornecendo uma propriedade booleana explícita para os clientes (frontend Next.js) desabilitarem os botões de compra quando o estoque esgotar.

4. **Endpoints REST**:
   - `GET /api/catalog`: retorna a listagem dos produtos disponíveis e suas quantidades remanescentes.
   - `GET /api/catalog/{id}`: retorna os detalhes de um produto específico ou `404 Not Found`.

---

## Alternativas Consideradas

* **Uso de Cache em Memória Local (`IMemoryCache`) ou Distribuído (Redis)**:
  - *Vantagem*: Redução de I/O no banco relacional sob tráfego massivo de navegação.
  - *Desvantagem*: Risco de exibir disponibilidade defasada (falsos positivos de estoque) e violação deliberada do escopo da Fatia 1 (Redis e estratégias de cache pertencem às fatias posteriores).
  - *Motivo da rejeição*: Na Fatia 1, o PostgreSQL é a fonte autoritativa imediata. Consultar diretamente o banco assegura que a defasagem entre o decremento e a consulta seja zero, estabelecendo a linha de base de comparação para as próximas fatias.

* **Retorno direto da Entidade `Product` na API Web**:
  - *Vantagem*: Evita a criação de classes DTO e etapas de mapeamento.
  - *Desvantagem*: Vaza estrutura interna do agregado para o cliente externo; se novos campos de controle interno forem adicionados futuramente ao `Product`, seriam expostos sem controle.
  - *Motivo da rejeição*: A utilização de DTOs é prática padrão para estabilidade de contratos de integração entre serviços e interfaces.

---

## Consequências

* **Positivas**:
  - Consulta determinística e consistente diretamente contra a base de dados.
  - Contrato claro com flag `isAvailable` consumível diretamente pela UI.
  - Testes unitários validam a regra de disponibilidade de forma isolada.

* **Negativas / Trade-offs**:
  - Cada requisição de catálogo gera uma consulta de leitura no PostgreSQL. Na Fatia 2 (testes de carga com 2.000 usuários virtuais), essa escolha servirá de métrica para demonstrar a necessidade de caching ou réplicas de leitura.
