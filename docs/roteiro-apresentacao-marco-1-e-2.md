# Roteiro Rápido de Apresentação (5 Slides — 3 a 5 Minutos)

- **Apresentador:** Saul Santos (`saulmarinho@example.com.br`)
- **Projeto:** Plataforma de Venda com Estoque Escasso (Cafés Especiais)

---

## Slide 1 — O Problema que Estamos Resolvendo
- **O que é o projeto:** Um e-commerce de cafés raros (lotes pequenos, ex.: **500 unidades**) onde **2.000 pessoas** tentam comprar ao mesmo tempo (*Flash Sale*).
- **Por que é difícil:**
  1. **Não pode vender além do estoque** (Zero *Overselling*).
  2. **Tem que responder rápido** (menos de `300 ms`), mesmo dependendo de um Gateway de Pagamento externo.

**🎤 Minha fala:**
> "Nosso projeto resolve o problema de vendas relâmpago de cafés raros: temos apenas 500 pacotes no estoque e 2.000 clientes clicando em comprar ao mesmo tempo. O sistema precisa garantir duas coisas: nunca vender 501 unidades (zero furo de estoque) e responder para o cliente em menos de 300 milissegundos."

---

## Slide 2 — Fatia 1: A Base do Sistema (Síncrona)
- **O que foi feito:**
  - Criamos o Front-end (**Next.js**), a API da Loja (**.NET 10**), o Simulador de Pagamento (**.NET 10**) e o Banco (**PostgreSQL**).
  - Fizemos a reserva de estoque direto no banco (`UPDATE ... WHERE stock_quantity > 0`) e a devolução automática da unidade se o cartão for recusado.
- **Por que foi feito assim primeiro:**
  - Para garantir que a regra de negócio e o estoque funcionassem 100% corretos antes de otimizar a velocidade.

**🎤 Minha fala:**
> "Na primeira etapa, construímos a versão síncrona completa: site, API, banco de dados e gateway de pagamento. Usamos uma trava atômica no próprio PostgreSQL que só desconta o estoque se for maior que zero, e devolve a unidade automaticamente se o pagamento for recusado."

---

## Slide 3 — Fatia 2 (Marco 1): O Teste de Carga e o Gargalo Descoberto
- **O que foi feito:**
  - Colocamos a ferramenta **`k6`** para simular **2.000 compradores simultâneos** disputando **500 unidades**.
- **O que descobrimos (Por que precisávamos mudar):**
  - **Estoque deu 100% certo:** Vendeu exatamente 500, bloqueou 1.500 e não negativou o estoque.
  - **A velocidade ficou ruim (`5,49 segundos`):** Como o pagamento externo demora `150 ms` por pessoa, quem ficava esperando o pagamento travava a fila dos outros compradores.

**🎤 Minha fala:**
> "No Marco 1, colocamos 2.000 usuários simultâneos no `k6` tentando comprar 500 cafés. A boa notícia é que o estoque funcionou perfeitamente: vendeu exatos 500 e não deu nenhum erro. Porém, o tempo de resposta chegou a **5,49 segundos** — muito acima da nossa meta de 300 milissegundos — porque a API ficava presa esperando o gateway de pagamento responder."

---

## Slide 4 — Fatia 3 (Marco 2): A Virada para Assíncrono com Fila
- **O que foi feito:**
  1. **Checkout Assíncrono (`202 Accepted`):** A API recebe o pedido, salva no banco e já libera o cliente na hora.
  2. **Transactional Outbox:** Salva o pedido e a mensagem da fila juntos no banco para **nunca perder nenhum pedido** se a fila cair.
  3. **Fila Particionada no RabbitMQ:** Organiza a reserva de estoque por produto em fila indiana rápida, e dispara o pagamento em segundo plano.
  4. **Idempotência:** Se o cliente clicar duas vezes em comprar, o sistema reconhece a chave e não duplica a compra.
- **Por que foi feito:**
  - Para tirar a espera do gateway de pagamento da frente do usuário sem perder segurança no estoque.

**🎤 Minha fala:**
> "Para resolver a lentidão no Marco 2, mudamos a integração para assíncrona usando **RabbitMQ**. Agora, quando o cliente clica em comprar, a API salva o pedido e já responde na hora que recebeu (`202 Accepted`).
> Usamos o padrão *Transactional Outbox* para garantir que nenhuma mensagem se perca entre o banco e o RabbitMQ, filas particionadas por produto para organizar a disputa do estoque sem travar o banco, e chave de idempotência para evitar cobrança duplicada se o usuário clicar duas vezes."

---

## Slide 5 — Resultado Final: Antes vs. Depois (Marco 1 vs. Marco 2)
- **Mesmo teste exato (`k6`):** 2.000 compradores disputando 500 cafés.

| O que medimos | Antes — Marco 1 (Síncrono) | Depois — Marco 2 (Assíncrono) | Resultado |
| :--- | :---: | :---: | :--- |
| **Tempo de resposta (`p95`)** | `5.490 ms` (5,5s) ❌ | **`275 ms`** ✅ | **95% mais rápido** (meta era `< 300 ms`) |
| **Tempo para atender os 2.000** | `20,2 segundos` | **`1,9 segundo`** | **10x mais rápido** |
| **Capacidade (req/s)** | `158 req/s` | **`741 req/s`** | **4,6x mais capacidade** |
| **Furo de estoque (*Overselling*)** | `0` ✅ | **`0`** ✅ | Vendeu exatos 500 nos dois |

**🎤 Minha fala:**
> "Rodando exatamente o mesmo teste de 2.000 compradores para 500 unidades no Marco 2, o tempo de resposta caiu de **5,49 segundos para 275 milissegundos** — uma redução de **95%**, batendo nossa meta de menos de 300ms. Atendemos os 2.000 clientes em menos de 2 segundos, aumentamos a capacidade em quase 5 vezes e continuamos com zero furo de estoque e 48 testes automatizados passando."
