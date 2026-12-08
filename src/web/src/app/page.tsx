"use client";

import { useState } from "react";
import { useCatalog } from "@/hooks/useCatalog";
import { useCheckout } from "@/hooks/useCheckout";
import { Header } from "@/components/layout/Header";
import { Footer } from "@/components/layout/Footer";
import { ProductGrid } from "@/components/catalog/ProductGrid";
import { CheckoutModal } from "@/components/checkout/CheckoutModal";
import { CheckoutFeedback } from "@/components/checkout/CheckoutFeedback";
import { Product } from "@/types/catalog";
import { CheckoutRequest } from "@/types/checkout";

export default function HomePage() {
  const { products, refresh } = useCatalog();
  const [selectedProduct, setSelectedProduct] = useState<Product | null>(null);

  const {
    isSubmitting,
    successData,
    errorData,
    executeCheckout,
    reset: resetCheckout,
  } = useCheckout(async () => {
    await refresh();
  });

  const handleOpenCheckout = (product: Product) => {
    if (!product.isAvailable) return;
    setSelectedProduct(product);
    resetCheckout();
  };

  const handleProcessCheckout = async (request: CheckoutRequest) => {
    const result = await executeCheckout(request);
    if (result.success) {
      setSelectedProduct(null);
    }
    await refresh();
  };

  return (
    <div className="min-h-screen flex flex-col bg-[#f5f0e5] text-[#17362c]">
      {/* Header da Loja */}
      <Header />

      {/* Hero Section Editorial */}
      <section className="relative overflow-hidden bg-[#17362c] text-[#f5f0e5] py-24 px-5 md:py-36">
        <div className="absolute inset-0 bg-[radial-gradient(#afbd9d_1px,transparent_1px)] [background-size:28px_28px] opacity-10" />
        <div className="max-w-7xl mx-auto relative z-10">
          <div className="max-w-3xl">
            <p className="mb-6 flex items-center gap-3 text-xs uppercase tracking-[0.26em] text-[#afbd9d]">
              <span className="h-px w-10 bg-[#afbd9d]" />
              Cafés especiais do Brasil
            </p>
            <h1 className="font-serif text-5xl sm:text-6xl md:text-8xl leading-[0.95] tracking-tight">
              Pausa para o que{" "}
              <span className="italic text-[#afbd9d] block mt-1">
                realmente importa.
              </span>
            </h1>
            <p className="mt-8 text-[#f5f0e5]/80 text-base md:text-lg max-w-lg leading-relaxed">
              Cafés selecionados na origem, torrados em pequenos lotes e
              enviados frescos para transformar o seu ritual diário.
            </p>
            <div className="mt-10">
              <a
                href="#catalogo"
                className="inline-flex items-center gap-4 border-b border-[#f5f0e5] pb-2 text-xs uppercase tracking-[0.2em] transition-all hover:gap-6"
              >
                Conheça os cafés
                <span>→</span>
              </a>
            </div>
          </div>
        </div>
      </section>

      {/* Catálogo de Cafés Especiais */}
      <section id="catalogo" className="py-24 px-5 max-w-7xl mx-auto w-full flex-1">
        <div className="flex flex-col md:flex-row md:items-end justify-between gap-6 mb-14">
          <div>
            <p className="text-xs uppercase tracking-[0.24em] text-[#a84e31] font-semibold mb-3">
              Nossa seleção
            </p>
            <h2 className="font-serif text-4xl md:text-6xl leading-none">
              Três origens,
              <span className="block italic font-normal mt-1">três histórias.</span>
            </h2>
          </div>
          <p className="max-w-sm text-sm leading-6 text-[#17362c]/65">
            Microlotes sazonais escolhidos pela doçura, equilíbrio e identidade
            de cada terroir brasileiro.
          </p>
        </div>

        {/* Notificação de Pedido */}
        <CheckoutFeedback
          successData={successData}
          errorData={errorData}
          onDismiss={resetCheckout}
        />

        {/* Vitrine dos Cafés */}
        <ProductGrid
          products={products}
          onSelectProduct={handleOpenCheckout}
        />
      </section>

      {/* Modal de Compra */}
      <CheckoutModal
        product={selectedProduct}
        isOpen={selectedProduct !== null}
        onClose={() => setSelectedProduct(null)}
        onSubmit={handleProcessCheckout}
        isSubmitting={isSubmitting}
      />

      {/* Seção Nossa História */}
      <section id="historia" className="bg-[#e6dfd0] py-20 px-5 md:py-28 border-t border-[#17362c]/10">
        <div className="max-w-7xl mx-auto grid md:grid-cols-2 gap-12 items-center">
          <div className="aspect-[4/3] overflow-hidden bg-[#17362c] rounded-xs flex items-center justify-center p-10 text-[#f5f0e5]">
            <div className="text-center space-y-4 max-w-md">
              <span className="inline-block text-xs uppercase tracking-[0.28em] text-[#afbd9d]">
                Torra Fresca · Lotes Numerados
              </span>
              <p className="font-serif text-3xl md:text-4xl italic leading-snug">
                &ldquo;Cada colheita carrega o clima, a altitude e o cuidado das famílias produtoras.&rdquo;
              </p>
              <div className="h-px w-16 bg-[#a84e31] mx-auto" />
              <p className="text-xs uppercase tracking-[0.2em] opacity-75">
                Caparaó · Mantiqueira · Chapada Diamantina
              </p>
            </div>
          </div>

          <div className="md:px-8">
            <p className="mb-4 text-xs uppercase tracking-[0.24em] text-[#a84e31] font-semibold">
              Do produtor à sua xícara
            </p>
            <h2 className="font-serif text-4xl md:text-6xl leading-[0.95]">
              Mais que café,
              <span className="block italic font-normal mt-1">
                uma corrente de cuidado.
              </span>
            </h2>
            <p className="mt-7 max-w-lg leading-7 text-[#17362c]/70 text-sm md:text-base">
              Trabalhamos em parceria direta com pequenos produtores.
              Respeitamos o tempo de cada colheita e torramos artesanalmente em
              pequenos lotes para revelar o melhor perfil sensorial de cada grão.
            </p>
          </div>
        </div>
      </section>

      {/* Rodapé da Loja */}
      <Footer />
    </div>
  );
}
