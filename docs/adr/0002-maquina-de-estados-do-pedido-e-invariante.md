# ADR 0002: Máquina de Estados do Pedido e Invariante de Estoque

* **Status:** Aceito
* **Data:** 2026-09-27
* **Autor:** Saul Santos / Equipe de Integração de Sistemas

---

## Contexto

A proposta define um sistema de venda sob condições de estoque escasso, onde a correção do comportamento depende de duas regras fundamentais:
1. **RN01 (Preservação da Invariante de Estoque)**: A soma de unidades reservadas e vendidas de um produto jamais pode exceder o estoque cadastrado ($\text{reservadas} + \text{vendidas} \le \text{estoque inicial}$).
2. **RN04 (Integridade de Transições)**: Transições de estado não previstas na máquina de estados do pedido devem ser terminantemente rejeitadas e registradas.
3. **RN03 (Dimensão do Pedido)**: Cada pedido corresponde a exatamente uma unidade de um único produto.

Para a Fatia 1, é exigido que essas regras sejam modeladas no domínio e cobertas integralmente por testes de unidade, antes de qualquer integração com a camada web ou de banco de dados.

---

## Decisão

1. **Máquina de Estados Explícita no Agregado `Order`**:
   - Os estados possíveis são expressos no enum tipado `OrderStatus`: `Created`, `StockReserved`, `PaymentApproved`, `Confirmed`, `PaymentFailed` e `ReservationReleased`.
   - As transições são controladas exclusivamente por métodos com semântica de negócio:
     - `ReserveStock()`: apenas de `Created` $\rightarrow$ `StockReserved`.
     - `ApprovePayment()`: apenas de `StockReserved` $\rightarrow$ `PaymentApproved`.
     - `Confirm()`: apenas de `PaymentApproved` $\rightarrow$ `Confirmed`.
     - `FailPayment(reason)`: apenas de `StockReserved` $\rightarrow$ `PaymentFailed`.
     - `ReleaseReservation()`: apenas de `PaymentFailed` $\rightarrow$ `ReservationReleased`.
   - Estados finais (`Confirmed`, `ReservationReleased`) são terminais e rejeitam qualquer mutação subsequente.
   - Tentativas de transição ilegais lançam `InvalidOrderStateTransitionException`, registrando o `OrderId`, o estado corrente e o estado pretendido, atendendo plenamente à RN04.

2. **Garantia da Invariante de Estoque em `Product`**:
   - A entidade `Product` mantém o controle tridimensional do estoque: `StockQuantity` (disponível), `ReservedUnits` (em reserva temporária) e `SoldUnits` (vendas confirmadas).
   - O método `IsInvariantPreserved()` verifica a fórmula matemática da RN01 a cada transição:
     $$\text{ReservedUnits} + \text{SoldUnits} \le \text{InitialStock} \quad \text{e} \quad \text{StockQuantity} = \text{InitialStock} - (\text{ReservedUnits} + \text{SoldUnits})$$
   - A tentativa de reservar sem estoque lança `OutOfStockException`, distinguindo o esgotamento de erros internos do sistema (RF02).

3. **Validação da Unidade Única (RN03)**:
   - A fábrica `Order.Create(...)` rejeita qualquer quantidade diferente de 1 com `ArgumentOutOfRangeException`.

---

## Alternativas Consideradas

* **Modelo de Domínio Anêmico (Getters/Setters públicos alterados pela camada de aplicação)**:
  - *Vantagem*: Facilidade inicial para serialização e persistência.
  - *Desvantagem*: Espalha as regras de transição e validação em serviços externos. Se um desenvolvedor ou processo esquecer de validar o estado anterior, o pedido pode pular de `Created` direto para `Confirmed` ou vender além do estoque, violando a RN04 e a RN01.
  - *Motivo da rejeição*: Inaceitável em um projeto cujo núcleo de estudo é a integridade transacional de um recurso escasso.

* **Adoção de Biblioteca Externa de Máquina de Estados (ex.: Stateless / MassTransit)**:
  - *Vantagem*: Sintaxe declarativa e suporte embutido a gráficos de transição.
  - *Desvantagem*: Adiciona dependência externa desnecessária para um grafo linear e determinístico de 6 estados; introduz complexidade acidental na compilação e teste do domínio.
  - *Motivo da rejeição*: Manter o domínio puro em C# 13/.NET 10 sem dependências externas maximiza o valor pedagógico e a velocidade de execução dos testes.

---

## Consequências

* **Positivas**:
  - Testes unitários executam em ~100 ms com isolamento absoluto.
  - Erros de transição e violações de invariante falham imediatamente em tempo de execução (*fail-fast*).
  - Tipagem rica que orienta diretamente a implementação dos endpoints da API na Etapa 2 e Etapa 3.

* **Negativas / Trade-offs**:
  - A persistência relacional exige construtores protegidos ou mapeamento explícito pelo micro-ORM (Dapper) para popular as propriedades privadas da entidade.
