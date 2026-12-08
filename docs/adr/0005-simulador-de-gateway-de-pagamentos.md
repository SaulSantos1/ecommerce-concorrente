# ADR 0005: Simulador de Gateway de Pagamentos Síncrono (OE3, RF02, RN06)

* **Status:** Aceito
* **Data:** 2026-09-27
* **Autor:** Saul Santos / Equipe de Integração de Sistemas

---

## Contexto

O objetivo educacional **OE3** da proposta acadêmica estabelece a necessidade de simular dependências externas críticas (como gateways de pagamento) com controle de latência e modos de falha, viabilizando testes determinísticos de cenários adversos sem custos com provedores reais.

Para a Fatia 1, o adquirente deve operar como um serviço HTTP síncrono independente em processo/contêiner próprio, com o seguinte comportamento:
1. Modo padrão: aprovação síncrona com latência baixa e configurável (100–300 ms);
2. Capacidade de simular recusa controlada para exercitar o fluxo alternativo de compensação e liberação de estoque (**RN06**).

---

## Decisão

1. **Serviço Web Autônomo (`PaymentGateway.API`)**:
   - Implementado como Web API independente em .NET 10, expondo a rota síncrona `POST /api/payments/process` e rodando em contêiner dedicado (`payment-gateway` na porta 5002).

2. **Injeção de Latência Configurável**:
   - Adicionada a configuração `Simulator:DelayMs` (padrão: 150 ms) no `appsettings.json`, sobrescrevível por variáveis de ambiente (`PaymentGateway__DelayMs`) no Docker Compose.
   - Aplica `await Task.Delay(delayMs, ct)` para reproduzir fielmente o tempo de processamento de rede e validação das adquirentes financeiras reais.

3. **Gatilho Determinístico para Simulação de Falhas**:
   - Em vez de recusas aleatórias probabilísticas, a recusa é acionada deterministicamente se o nome ou e-mail do comprador contiver termos-chave: `"recusa"`, `"rejeit"` ou `"fail"`, ou se o valor for menor ou igual a zero.
   - Cenário padrão (sem os termos-chave): retorna imediatamente autorização concedida (`approved: true`) acompanhada de um código de transação único (`tx_sim_...`).
   - Cenário de recusa: retorna `approved: false` com a mensagem `"Transação não autorizada pela emissora do cartão"`, permitindo que os testes e os usuários da interface verifiquem a liberação da reserva no catálogo.

---

## Alternativas Consideradas

* **Simulador Embutido em Memória na Store.API (Mock interno)**:
  - *Vantagem*: Não exige criar um contêiner ou processo separado.
  - *Desvantagem*: Não exercita pilha de rede HTTP real, sockets, serialização JSON e conexões TCP entre processos Docker.
  - *Motivo da rejeição*: Viola diretamente a exigência de arquitetura e o objetivo OE3 de lidar com integrações externas autênticas.

* **Comportamento Aleatório / Probabilístico (ex.: 10% de recusa randômica)**:
  - *Vantagem*: Aproxima-se da taxa estatística de aprovação de e-commerces.
  - *Desvantagem*: Gera testes automatizados não determinísticos (*flaky tests*) que falham aleatoriamente em pipelines de integração contínua (CI/CD) e durante demonstrações acadêmicas.
  - *Motivo da rejeição*: A previsibilidade é indispensável para testes de integração e experimentos controlados de carga.

---

## Consequências

* **Positivas**:
  - Dependência externa desacoplada operando através da rede Docker.
  - Reprodutibilidade total em testes de unidade, testes de integração com Testcontainers e no teste manual pela interface web.
  - Latência ajustável sem recompilação.

* **Negativas / Trade-offs**:
  - Exige a inicialização do contêiner `payment-gateway` para o fluxo de checkout da loja operar em ambiente integrado.
