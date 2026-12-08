import { useMemo, useState, type ReactNode } from "react";

type Product = {
  id: number;
  name: string;
  origin: string;
  notes: string;
  price: number;
  image: string;
};

const products: Product[] = [
  {
    id: 1,
    name: "Serra do Caparaó",
    origin: "Espírito Santo · 250g",
    notes: "Caramelo, cacau e frutas amarelas",
    price: 48,
    image:
      "https://images.unsplash.com/photo-1696568720409-fd8d89eafa1d?auto=format&fit=crop&w=1000&q=85",
  },
  {
    id: 2,
    name: "Mantiqueira",
    origin: "Minas Gerais · 250g",
    notes: "Mel, castanha e chocolate ao leite",
    price: 52,
    image:
      "https://images.unsplash.com/photo-1696568720340-511ebe9c838d?auto=format&fit=crop&w=1000&q=85",
  },
  {
    id: 3,
    name: "Chapada Diamantina",
    origin: "Bahia · 250g",
    notes: "Rapadura, laranja e especiarias",
    price: 56,
    image:
      "https://images.unsplash.com/photo-1585849603483-3801c6ff7a1d?auto=format&fit=crop&w=1000&q=85",
  },
];

const formatMoney = (value: number) =>
  new Intl.NumberFormat("pt-BR", {
    style: "currency",
    currency: "BRL",
  }).format(value);

function Icon({
  children,
  size = 20,
  className = "",
}: {
  children: ReactNode;
  size?: number;
  className?: string;
}) {
  return (
    <svg
      aria-hidden="true"
      className={className}
      fill="none"
      height={size}
      viewBox="0 0 24 24"
      width={size}
    >
      {children}
    </svg>
  );
}

function Logo() {
  return (
    <button
      className="group flex items-center gap-3 text-left"
      onClick={() => window.scrollTo({ top: 0, behavior: "smooth" })}
      type="button"
    >
      <span className="grid size-9 place-items-center rounded-full border border-current">
        <Icon size={18}>
          <path
            d="M7.5 17.5c5.5 0 9-3.4 9-10-5.5 0-9 3.4-9 10Zm0 0c1.2-3.3 3.4-5.8 6.4-7.4M7.5 17.5c-1.5-.9-2.4-2.3-2.8-4.1"
            stroke="currentColor"
            strokeLinecap="round"
            strokeLinejoin="round"
            strokeWidth="1.4"
          />
        </Icon>
      </span>
      <span>
        <span className="block font-display text-xl leading-none tracking-wide">
          Grupo Café
        </span>
        <span className="mt-1 block text-[8px] uppercase tracking-[0.28em] opacity-60">
          Torrefação brasileira
        </span>
      </span>
    </button>
  );
}

function App() {
  const [cart, setCart] = useState<Record<number, number>>({});
  const [cartOpen, setCartOpen] = useState(false);
  const [checkout, setCheckout] = useState(false);
  const [finished, setFinished] = useState(false);

  const count = Object.values(cart).reduce((sum, quantity) => sum + quantity, 0);
  const subtotal = products.reduce(
    (sum, product) => sum + product.price * (cart[product.id] || 0),
    0,
  );
  const shipping = subtotal >= 120 || subtotal === 0 ? 0 : 12;
  const total = subtotal + shipping;

  const cartProducts = useMemo(
    () => products.filter((product) => cart[product.id]),
    [cart],
  );

  const add = (id: number) => {
    setCart((current) => ({ ...current, [id]: (current[id] || 0) + 1 }));
    setCartOpen(true);
  };

  const changeQuantity = (id: number, change: number) =>
    setCart((current) => {
      const next = Math.max(0, (current[id] || 0) + change);
      const updated = { ...current, [id]: next };
      if (!next) delete updated[id];
      return updated;
    });

  const openCheckout = () => {
    setCartOpen(false);
    setCheckout(true);
    setFinished(false);
    window.scrollTo({ top: 0, behavior: "smooth" });
  };

  if (checkout) {
    return (
      <Checkout
        cart={cart}
        finished={finished}
        shipping={shipping}
        subtotal={subtotal}
        total={total}
        onBack={() => setCheckout(false)}
        onFinish={() => setFinished(true)}
      />
    );
  }

  return (
    <main className="min-h-screen bg-cream text-forest">
      <header className="absolute inset-x-0 top-0 z-20 border-b border-white/20 text-cream">
        <div className="mx-auto flex max-w-7xl items-center justify-between px-5 py-5 md:px-10">
          <Logo />
          <nav className="hidden items-center gap-8 text-xs uppercase tracking-[0.18em] md:flex">
            <a className="transition-opacity hover:opacity-60" href="#cafes">
              Nossos cafés
            </a>
          </nav>
          <button
            aria-label={`Abrir carrinho com ${count} itens`}
            className="relative grid size-11 place-items-center rounded-full border border-white/40 transition-colors hover:bg-white hover:text-forest"
            onClick={() => setCartOpen(true)}
            type="button"
          >
            <Icon>
              <path
                d="M4 6h2l2 10h9l2-7H7m3 11h.01M17 20h.01"
                stroke="currentColor"
                strokeLinecap="round"
                strokeLinejoin="round"
                strokeWidth="1.5"
              />
            </Icon>
            {count > 0 && (
              <span className="absolute -right-1 -top-1 grid size-5 place-items-center rounded-full bg-rust text-[10px] font-bold text-white">
                {count}
              </span>
            )}
          </button>
        </div>
      </header>

      <section className="relative min-h-[760px] overflow-hidden bg-forest text-cream md:min-h-[820px]">
        <img
          alt="Copo de café em uma composição minimalista"
          className="absolute inset-0 h-full w-full object-cover opacity-45 mix-blend-luminosity"
          src="https://images.unsplash.com/photo-1586250351431-82f5704ff62e?auto=format&fit=crop&w=2000&q=90"
        />
        <div className="absolute inset-0 bg-gradient-to-r from-forest via-forest/75 to-transparent" />
        <div className="relative mx-auto flex min-h-[760px] max-w-7xl items-end px-5 pb-20 pt-40 md:min-h-[820px] md:items-center md:px-10 md:pb-0 md:pt-24">
          <div className="max-w-3xl">
            <p className="mb-6 flex items-center gap-3 text-xs uppercase tracking-[0.26em] text-sage">
              <span className="h-px w-10 bg-sage" />
              Cafés especiais do Brasil
            </p>
            <h1 className="font-display text-6xl leading-[0.9] tracking-[-0.03em] sm:text-7xl md:text-[104px]">
              Pausa para o que
              <span className="block italic text-sage">realmente importa.</span>
            </h1>
            <p className="mt-8 max-w-lg text-base leading-7 text-cream/75 md:text-lg">
              Cafés selecionados na origem, torrados em pequenos lotes e
              enviados frescos para transformar o seu ritual diário.
            </p>
            <a
              className="mt-9 inline-flex items-center gap-4 border-b border-cream pb-2 text-xs uppercase tracking-[0.2em] transition-all hover:gap-6"
              href="#cafes"
            >
              Conheça os cafés
              <Icon size={17}>
                <path
                  d="M5 12h14m-5-5 5 5-5 5"
                  stroke="currentColor"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  strokeWidth="1.5"
                />
              </Icon>
            </a>
          </div>
        </div>
        <p className="absolute bottom-8 right-10 hidden origin-bottom-right -rotate-90 text-[9px] uppercase tracking-[0.3em] text-cream/50 lg:block">
          Role para descobrir
        </p>
      </section>

      <section className="px-5 py-24 md:px-10 md:py-32" id="cafes">
        <div className="mx-auto max-w-7xl">
          <div className="mb-12 flex flex-col justify-between gap-6 md:mb-16 md:flex-row md:items-end">
            <div>
              <p className="mb-3 text-xs uppercase tracking-[0.24em] text-rust">
                Nossa seleção
              </p>
              <h2 className="font-display text-5xl leading-none md:text-7xl">
                Três origens,
                <span className="block italic">três histórias.</span>
              </h2>
            </div>
            <p className="max-w-sm text-sm leading-6 text-forest/60">
              Microlotes sazonais escolhidos pela doçura, equilíbrio e
              identidade de cada terroir.
            </p>
          </div>

          <div className="grid gap-10 md:grid-cols-3 md:gap-6">
            {products.map((product, index) => (
              <article className="group" key={product.id}>
                <div className="relative aspect-[4/5] overflow-hidden bg-sand">
                  <img
                    alt={`Café ${product.name}`}
                    className="h-full w-full object-cover transition-transform duration-700 group-hover:scale-105"
                    src={product.image}
                  />
                  <span className="absolute left-4 top-4 rounded-full bg-cream/90 px-3 py-1 text-[10px] uppercase tracking-[0.18em] backdrop-blur">
                    Lote 0{index + 1}
                  </span>
                  <button
                    className="absolute bottom-4 right-4 grid size-12 translate-y-2 place-items-center rounded-full bg-cream text-forest opacity-0 shadow-lg transition-all duration-300 hover:bg-rust hover:text-white group-hover:translate-y-0 group-hover:opacity-100 md:grid"
                    onClick={() => add(product.id)}
                    type="button"
                    aria-label={`Adicionar ${product.name} ao carrinho`}
                  >
                    <Icon>
                      <path
                        d="M12 5v14M5 12h14"
                        stroke="currentColor"
                        strokeLinecap="round"
                        strokeWidth="1.5"
                      />
                    </Icon>
                  </button>
                </div>
                <div className="border-b border-forest/15 py-5">
                  <div className="flex items-start justify-between gap-4">
                    <div>
                      <h3 className="font-display text-2xl">{product.name}</h3>
                      <p className="mt-1 text-[10px] uppercase tracking-[0.18em] text-forest/50">
                        {product.origin}
                      </p>
                    </div>
                    <p className="pt-1 text-sm font-semibold">
                      {formatMoney(product.price)}
                    </p>
                  </div>
                  <p className="mt-4 text-sm italic text-forest/60">
                    {product.notes}
                  </p>
                  <button
                    className="mt-5 flex w-full items-center justify-center gap-2 bg-forest py-3 text-xs uppercase tracking-[0.18em] text-cream transition-colors hover:bg-rust md:hidden"
                    onClick={() => add(product.id)}
                    type="button"
                  >
                    Adicionar
                    <Icon size={16}>
                      <path
                        d="M12 5v14M5 12h14"
                        stroke="currentColor"
                        strokeLinecap="round"
                        strokeWidth="1.5"
                      />
                    </Icon>
                  </button>
                </div>
              </article>
            ))}
          </div>
        </div>
      </section>

      <section className="bg-sand px-5 py-20 md:px-10 md:py-28" id="historia">
        <div className="mx-auto grid max-w-7xl gap-12 md:grid-cols-2 md:items-center">
          <div className="aspect-[4/3] overflow-hidden">
            <img
              alt="Xícara de café sobre uma mesa"
              className="h-full w-full object-cover"
              src="https://images.unsplash.com/photo-1696568720340-511ebe9c838d?auto=format&fit=crop&w=1200&q=85"
            />
          </div>
          <div className="md:px-12">
            <p className="mb-4 text-xs uppercase tracking-[0.24em] text-rust">
              Do produtor à sua xícara
            </p>
            <h2 className="font-display text-5xl leading-[0.95] md:text-6xl">
              Mais que café,
              <span className="block italic">uma corrente de cuidado.</span>
            </h2>
            <p className="mt-7 max-w-lg leading-7 text-forest/65">
              Trabalhamos em parceria direta com pequenos produtores.
              Respeitamos o tempo de cada colheita e torramos para revelar o
              melhor de cada grão.
            </p>
          </div>
        </div>
      </section>

      <footer className="bg-forest px-5 py-12 text-cream md:px-10">
        <div className="mx-auto flex max-w-7xl flex-col gap-8 md:flex-row md:items-end md:justify-between">
          <Logo />
          <div className="text-xs leading-6 text-cream/55">
            <p>Feito com calma no Brasil.</p>
            <p>© 2026 Grupo Café.</p>
          </div>
        </div>
      </footer>

      {cartOpen && (
        <Cart
          cart={cart}
          cartProducts={cartProducts}
          shipping={shipping}
          subtotal={subtotal}
          onChange={changeQuantity}
          onCheckout={openCheckout}
          onClose={() => setCartOpen(false)}
        />
      )}
    </main>
  );
}

function Cart({
  cart,
  cartProducts,
  shipping,
  subtotal,
  onChange,
  onCheckout,
  onClose,
}: {
  cart: Record<number, number>;
  cartProducts: Product[];
  shipping: number;
  subtotal: number;
  onChange: (id: number, amount: number) => void;
  onCheckout: () => void;
  onClose: () => void;
}) {
  return (
    <div className="fixed inset-0 z-50 flex justify-end">
      <button
        aria-label="Fechar carrinho"
        className="absolute inset-0 cursor-default bg-forest/50 backdrop-blur-sm"
        onClick={onClose}
        type="button"
      />
      <aside
        aria-label="Seu carrinho"
        className="relative flex h-full w-full max-w-md flex-col bg-cream p-6 shadow-2xl sm:p-8"
      >
        <div className="flex items-center justify-between border-b border-forest/15 pb-5">
          <h2 className="font-display text-3xl">Seu carrinho</h2>
          <button
            aria-label="Fechar carrinho"
            className="grid size-10 place-items-center rounded-full border border-forest/20 transition-colors hover:bg-forest hover:text-cream"
            onClick={onClose}
            type="button"
          >
            <Icon>
              <path
                d="m6 6 12 12M18 6 6 18"
                stroke="currentColor"
                strokeLinecap="round"
                strokeWidth="1.5"
              />
            </Icon>
          </button>
        </div>

        {cartProducts.length === 0 ? (
          <div className="flex flex-1 flex-col items-center justify-center text-center">
            <span className="mb-5 grid size-16 place-items-center rounded-full bg-sand">
              <Icon size={26}>
                <path
                  d="M4 6h2l2 10h9l2-7H7m3 11h.01M17 20h.01"
                  stroke="currentColor"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  strokeWidth="1.5"
                />
              </Icon>
            </span>
            <h3 className="font-display text-3xl">Seu carrinho está vazio</h3>
            <p className="mt-2 max-w-xs text-sm leading-6 text-forest/60">
              Escolha um dos nossos cafés e comece o seu ritual.
            </p>
            <button
              className="mt-7 border-b border-forest pb-1 text-xs uppercase tracking-[0.18em]"
              onClick={onClose}
              type="button"
            >
              Explorar cafés
            </button>
          </div>
        ) : (
          <>
            <div className="flex-1 overflow-auto py-3">
              {cartProducts.map((product) => (
                <div
                  className="flex gap-4 border-b border-forest/10 py-5"
                  key={product.id}
                >
                  <img
                    alt=""
                    className="size-20 object-cover"
                    src={product.image}
                  />
                  <div className="flex min-w-0 flex-1 flex-col justify-between">
                    <div className="flex justify-between gap-3">
                      <div>
                        <h3 className="font-display text-lg leading-tight">
                          {product.name}
                        </h3>
                        <p className="mt-1 text-[9px] uppercase tracking-[0.15em] text-forest/50">
                          {product.origin}
                        </p>
                      </div>
                      <p className="text-sm font-semibold">
                        {formatMoney(product.price * cart[product.id])}
                      </p>
                    </div>
                    <div className="flex w-fit items-center border border-forest/20">
                      <button
                        aria-label={`Remover uma unidade de ${product.name}`}
                        className="grid size-7 place-items-center hover:bg-sand"
                        onClick={() => onChange(product.id, -1)}
                        type="button"
                      >
                        −
                      </button>
                      <span className="w-7 text-center text-xs">
                        {cart[product.id]}
                      </span>
                      <button
                        aria-label={`Adicionar uma unidade de ${product.name}`}
                        className="grid size-7 place-items-center hover:bg-sand"
                        onClick={() => onChange(product.id, 1)}
                        type="button"
                      >
                        +
                      </button>
                    </div>
                  </div>
                </div>
              ))}
            </div>
            <div className="border-t border-forest/15 pt-5">
              <div className="mb-2 flex justify-between text-sm text-forest/65">
                <span>Subtotal</span>
                <span>{formatMoney(subtotal)}</span>
              </div>
              <div className="flex justify-between text-sm text-forest/65">
                <span>Entrega</span>
                <span>{shipping === 0 ? "Grátis" : formatMoney(shipping)}</span>
              </div>
              <p className="mt-3 text-[10px] uppercase tracking-[0.12em] text-forest/45">
                Frete grátis em pedidos acima de R$ 120
              </p>
              <button
                className="mt-6 flex w-full items-center justify-between bg-forest px-5 py-4 text-xs uppercase tracking-[0.18em] text-cream transition-colors hover:bg-rust"
                onClick={onCheckout}
                type="button"
              >
                Ir para o checkout
                <Icon size={18}>
                  <path
                    d="M5 12h14m-5-5 5 5-5 5"
                    stroke="currentColor"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    strokeWidth="1.5"
                  />
                </Icon>
              </button>
            </div>
          </>
        )}
      </aside>
    </div>
  );
}

function Checkout({
  cart,
  finished,
  shipping,
  subtotal,
  total,
  onBack,
  onFinish,
}: {
  cart: Record<number, number>;
  finished: boolean;
  shipping: number;
  subtotal: number;
  total: number;
  onBack: () => void;
  onFinish: () => void;
}) {
  if (finished) {
    return (
      <main className="grid min-h-screen place-items-center bg-cream px-5 text-forest">
        <div className="max-w-lg text-center">
          <span className="mx-auto mb-7 grid size-20 place-items-center rounded-full bg-forest text-cream">
            <Icon size={34}>
              <path
                d="m6 12 4 4 8-9"
                stroke="currentColor"
                strokeLinecap="round"
                strokeLinejoin="round"
                strokeWidth="1.5"
              />
            </Icon>
          </span>
          <p className="mb-3 text-xs uppercase tracking-[0.24em] text-rust">
            Pedido #GC2408
          </p>
          <h1 className="font-display text-5xl md:text-7xl">
            Café a caminho.
          </h1>
          <p className="mx-auto mt-5 max-w-md leading-7 text-forest/60">
            Recebemos seu pedido. Você receberá os detalhes e o código de
            rastreio por e-mail em breve.
          </p>
          <button
            className="mt-8 border-b border-forest pb-2 text-xs uppercase tracking-[0.18em]"
            onClick={onBack}
            type="button"
          >
            Voltar à loja
          </button>
        </div>
      </main>
    );
  }

  return (
    <main className="min-h-screen bg-cream text-forest">
      <header className="border-b border-forest/15">
        <div className="mx-auto flex max-w-6xl items-center justify-between px-5 py-5 md:px-10">
          <Logo />
          <button
            className="flex items-center gap-2 text-xs uppercase tracking-[0.16em]"
            onClick={onBack}
            type="button"
          >
            <Icon size={16}>
              <path
                d="M19 12H5m5-5-5 5 5 5"
                stroke="currentColor"
                strokeLinecap="round"
                strokeLinejoin="round"
                strokeWidth="1.5"
              />
            </Icon>
            Voltar
          </button>
        </div>
      </header>

      <div className="mx-auto grid max-w-6xl gap-12 px-5 py-12 md:grid-cols-[1.2fr_.8fr] md:px-10 md:py-20">
        <form
          onSubmit={(event) => {
            event.preventDefault();
            onFinish();
          }}
        >
          <p className="mb-3 text-xs uppercase tracking-[0.24em] text-rust">
            Finalizar pedido
          </p>
          <h1 className="font-display text-5xl md:text-6xl">
            Quase na sua xícara.
          </h1>

          <fieldset className="mt-10 border-0 p-0">
            <legend className="mb-5 font-display text-2xl">
              Seus dados
            </legend>
            <div className="grid gap-4 sm:grid-cols-2">
              <label className="text-[10px] uppercase tracking-[0.16em] text-forest/60">
                Nome completo
                <input
                  className="mt-2 w-full border border-forest/20 bg-transparent px-4 py-3 text-sm normal-case tracking-normal outline-none transition-colors focus:border-forest"
                  name="name"
                  required
                />
              </label>
              <label className="text-[10px] uppercase tracking-[0.16em] text-forest/60">
                E-mail
                <input
                  className="mt-2 w-full border border-forest/20 bg-transparent px-4 py-3 text-sm normal-case tracking-normal outline-none transition-colors focus:border-forest"
                  name="email"
                  required
                  type="email"
                />
              </label>
              <label className="text-[10px] uppercase tracking-[0.16em] text-forest/60 sm:col-span-2">
                Endereço
                <input
                  className="mt-2 w-full border border-forest/20 bg-transparent px-4 py-3 text-sm normal-case tracking-normal outline-none transition-colors focus:border-forest"
                  name="address"
                  required
                />
              </label>
              <label className="text-[10px] uppercase tracking-[0.16em] text-forest/60">
                Cidade
                <input
                  className="mt-2 w-full border border-forest/20 bg-transparent px-4 py-3 text-sm normal-case tracking-normal outline-none transition-colors focus:border-forest"
                  name="city"
                  required
                />
              </label>
              <label className="text-[10px] uppercase tracking-[0.16em] text-forest/60">
                CEP
                <input
                  className="mt-2 w-full border border-forest/20 bg-transparent px-4 py-3 text-sm normal-case tracking-normal outline-none transition-colors focus:border-forest"
                  inputMode="numeric"
                  name="postal-code"
                  placeholder="00000-000"
                  required
                />
              </label>
            </div>
          </fieldset>

          <fieldset className="mt-10 border-0 p-0">
            <legend className="mb-5 font-display text-2xl">Pagamento</legend>
            <label className="flex cursor-pointer items-center gap-3 border border-forest bg-white/40 p-4 text-sm">
              <input defaultChecked name="payment" type="radio" />
              Cartão de crédito
              <span className="ml-auto text-xs text-forest/45">
                VISA · MASTERCARD
              </span>
            </label>
            <label className="mt-3 flex cursor-pointer items-center gap-3 border border-forest/20 p-4 text-sm">
              <input name="payment" type="radio" />
              Pix
              <span className="ml-auto text-xs text-forest/45">5% OFF</span>
            </label>
          </fieldset>

          <button
            className="mt-8 flex w-full items-center justify-between bg-forest px-6 py-5 text-xs uppercase tracking-[0.18em] text-cream transition-colors hover:bg-rust"
            type="submit"
          >
            Confirmar pedido
            <span>{formatMoney(total)}</span>
          </button>
        </form>

        <aside className="h-fit bg-sand p-6 md:sticky md:top-8 md:p-8">
          <h2 className="font-display text-3xl">Resumo do pedido</h2>
          <div className="mt-6">
            {products
              .filter((product) => cart[product.id])
              .map((product) => (
                <div
                  className="flex gap-4 border-b border-forest/10 py-4"
                  key={product.id}
                >
                  <div className="relative">
                    <img
                      alt=""
                      className="size-16 object-cover"
                      src={product.image}
                    />
                    <span className="absolute -right-2 -top-2 grid size-5 place-items-center rounded-full bg-forest text-[9px] text-cream">
                      {cart[product.id]}
                    </span>
                  </div>
                  <div className="flex flex-1 items-center justify-between gap-3">
                    <div>
                      <h3 className="font-display text-lg">{product.name}</h3>
                      <p className="text-[9px] uppercase tracking-[0.13em] text-forest/50">
                        250g · Em grãos
                      </p>
                    </div>
                    <p className="text-sm">
                      {formatMoney(product.price * cart[product.id])}
                    </p>
                  </div>
                </div>
              ))}
          </div>
          <div className="mt-6 space-y-3 text-sm">
            <div className="flex justify-between text-forest/60">
              <span>Subtotal</span>
              <span>{formatMoney(subtotal)}</span>
            </div>
            <div className="flex justify-between text-forest/60">
              <span>Entrega</span>
              <span>{shipping ? formatMoney(shipping) : "Grátis"}</span>
            </div>
            <div className="flex justify-between border-t border-forest/15 pt-4 font-semibold">
              <span>Total</span>
              <span className="font-display text-2xl">
                {formatMoney(total)}
              </span>
            </div>
          </div>
        </aside>
      </div>
    </main>
  );
}

export default App;
