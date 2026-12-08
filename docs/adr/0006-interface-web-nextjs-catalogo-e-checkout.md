# ADR 0006: Interface Web em Next.js para Catálogo e Checkout (RF01, RF02, RN03)

* **Status:** Aceito
* **Data:** 2026-09-27
* **Autor:** Saul Santos / Equipe de Integração de Sistemas

---

## Contexto

A proposta define como tecnologia de interface o framework **Next.js com TypeScript e Tailwind CSS**.
Os requisitos visuais e funcionais compreendem:
1. **RF01**: Consulta ao catálogo e disponibilidade com defasagem máxima de dois segundos; desabilitação do início de compra quando o estoque estiver zerado;
2. **RF02**: Formulário de compra direta síncrona com 1 unidade por pedido (**RN03**);
3. **RN06**: Apresentação visual clara e diferenciada entre aprovação da compra, esgotamento de estoque e recusa de pagamento com liberação de reserva;
4. **Isolamento de Checkout Seguro**: Necessidade de estruturar a aplicação de forma modular para suportar tanto o checkout em modal/drawer quanto uma rota/subdomínio dedicado de alta segurança (`secure.[url]`).

A pasta `referencia-visual-front` (React + Vite) forneceu a identidade visual (layout, cores sensoriais de torrefação e tipografia), mas suas dependências e regras de carrinho multi-item foram descartadas em favor da stack e regras oficiais da Fatia 1.

---

## Decisão

1. **Arquitetura Modular em Camadas (`src/web/src`)**:
   - `types/`: Tipagem estrita de domínio (`catalog.ts`, `checkout.ts`) com união discriminada de estados (`CheckoutState`);
   - `services/`: Camada de I/O desacoplada (`catalogService.ts`, `checkoutService.ts`, `api.ts`), com fallbacks de demonstração e mapeamento de erros tipados (`ApiError`);
   - `hooks/`: Gerenciamento de estado e reatividade com hooks reutilizáveis (`useCatalog.ts` para polling e cache; `useCheckout.ts` para ciclo de vida do checkout);
   - `components/`: Componentes atômicos e desacoplados divididos por responsabilidade:
     - `catalog/` (`ProductCard`, `ProductGrid`, `StockBadge`);
     - `checkout/` (`CheckoutForm`, `CheckoutModal`, `OrderSummary`, `CheckoutFeedback`);
     - `layout/` (`Header`, `Footer`, `SystemStatusBanner`);
     - `ui/` (`Spinner`).

2. **Suporte a Checkout em Subdomínio / Rota Dedicada (`secure.[url]`)**:
   - Criada a rota dedicada `src/web/src/app/checkout/page.tsx` com `Suspense` e `useSearchParams()`.
   - Essa rota pode ser mapeada diretamente para `https://secure.meudominio.com/checkout?productId=...` em ambientes de produção com certificados SSL/TLS dedicados ou PCI-DSS.
   - Compartilha exatamente os mesmos componentes visuais e regras de negócio do modal inline.

3. **Atendimento ao RF01 (Catálogo e Disponibilidade)**:
   - Polling a cada 3 segundos e gatilho sob demanda ("Atualizar Estoque"), garantindo que a disponibilidade reflita o estado efetivo do PostgreSQL.
   - Badges dinâmicos de escassez (`Disponível`, `Últimas N unidades!`, `Esgotado`).
   - Quando `stockQuantity === 0`, o botão de compra é desabilitado visual e funcionalmente (`disabled`), impedindo o início da transação.

4. **Atendimento ao RF02 e RN03 (Checkout Síncrono)**:
   - Formulário de compra que restringe a quantidade estritamente a 1 unidade.
   - Chamada síncrona a `POST /api/checkout`. Durante o processamento (150ms de latência simulada), exibe spinner de carregamento (*loading state*).
   - Apresentação de mensagens didáticas:
     - **Sucesso (200 OK)**: exibe o ID do pedido, código da transação do gateway e estado final `Confirmed`.
     - **Esgotamento (`OUT_OF_STOCK` - 422)**: alerta visual esclarecendo que a reserva condicional atômica no banco retornou zero linhas afetadas e nenhuma cobrança foi gerada.
     - **Recusa (`PAYMENT_REJECTED` - 422)**: esclarece que o pagamento foi rejeitado e a reserva foi liberada via compensação imediata (**RN06**).
   - Caixa de dica de teste para os avaliadores simularem recusa usando o termo `"recusa"` no nome do comprador.

---

## Alternativas Consideradas

* **Componente Monolítico de Página Única**:
  - *Vantagem*: Todo o código em um único arquivo `page.tsx`.
  - *Desvantagem*: Fortemente acoplado; impossibilita reutilizar o formulário em uma rota isolada `secure.[url]`; dificulta manutenção e testes de componentes visuais.
  - *Motivo da rejeição*: Não atende ao requisito de organização e desacoplamento para subdomínio seguro.

* **Reaproveitamento Direto do Código React + Vite de `referencia-visual-front`**:
  - *Vantagem*: Pouparia reescrita de código da interface.
  - *Desvantagem*: Descumprimento frontal da proposta do projeto acadêmico (que exige Next.js); o protótipo Vite continha lógica de carrinho com múltiplas quantidades e cálculo de frete que violam explicitamente a regra de 1 unidade da Fatia 1 (**RN03**).
  - *Motivo da rejeição*: Fidelidade estrita aos requisitos e tecnologias da proposta acadêmica.

---

## Consequências

* **Positivas**:
  - Arquitetura limpa, manutenível e extensível, com desacoplamento total entre apresentação, regras de negócio e chamadas de rede.
  - Pronta para ser implantada tanto monoliticamente quanto dividida em subdomínio seguro (`secure.[url]`).
  - Prerenderização estática (SSG) de todas as rotas (`/` e `/checkout`) com 0 erros de compilação ou de TypeScript.

* **Negativas / Trade-offs**:
  - Maior quantidade de arquivos modulares organizados no projeto.
