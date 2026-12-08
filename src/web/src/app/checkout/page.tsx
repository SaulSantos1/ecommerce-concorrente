"use client";

import { Suspense, useState } from "react";
import { useSearchParams, useRouter } from "next/navigation";
import Link from "next/link";
import { useCatalog } from "@/hooks/useCatalog";
import { useCheckout } from "@/hooks/useCheckout";
import { Header } from "@/components/layout/Header";
import { Footer } from "@/components/layout/Footer";
import { CheckoutForm } from "@/components/checkout/CheckoutForm";
import { CheckoutFeedback } from "@/components/checkout/CheckoutFeedback";
import { Spinner } from "@/components/ui/Spinner";
import { Product } from "@/types/catalog";
import { CheckoutRequest } from "@/types/checkout";

function CheckoutPageInner() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const initialProductId = searchParams.get("productId") || searchParams.get("id");

  const { products, refresh: refreshCatalog } = useCatalog();
  const [selectedProductId, setSelectedProductId] = useState<string>(
    initialProductId || (products[0]?.id ?? "")
  );

  const selectedProduct: Product | undefined =
    products.find((p) => p.id === selectedProductId) || products[0];

  const {
    isSubmitting,
    successData,
    errorData,
    executeCheckout,
    reset: resetCheckout,
  } = useCheckout(async () => {
    await refreshCatalog();
  });

  const handleProcessCheckout = async (request: CheckoutRequest) => {
    await executeCheckout(request);
    await refreshCatalog();
  };

  return (
    <div className="min-h-screen flex flex-col bg-[#f5f0e5] text-[#17362c]">
      <Header secureBadge={true} />

      <main className="flex-1 max-w-4xl mx-auto w-full px-5 py-12">
        <div className="mb-8">
          <Link
            href="/"
            className="text-xs uppercase tracking-wider text-[#17362c]/70 hover:text-[#17362c] flex items-center gap-1 mb-4"
          >
            ← Voltar para o Catálogo
          </Link>

          <div className="flex flex-col md:flex-row md:items-center justify-between gap-4 border-b border-[#17362c]/10 pb-6">
            <div>
              <p className="text-xs uppercase tracking-[0.24em] text-[#a84e31] font-semibold">
                Checkout Seguro · Fatia 1 (RF02)
              </p>
              <h1 className="font-serif text-3xl md:text-4xl mt-1 font-bold">
                Finalizar Compra
              </h1>
            </div>

            <div className="flex items-center gap-2 bg-emerald-50 border border-emerald-300 text-emerald-900 px-3 py-1.5 rounded-sm text-xs">
              <span className="size-2 rounded-full bg-emerald-500 animate-pulse" />
              <span>Transação protegida com reserva atômica no banco</span>
            </div>
          </div>
        </div>

        {/* Feedback de Sucesso ou Erro */}
        <CheckoutFeedback
          successData={successData}
          errorData={errorData}
          onDismiss={resetCheckout}
        />

        {successData ? (
          <div className="bg-white border border-[#17362c]/10 p-8 text-center space-y-4 rounded-xs">
            <h2 className="font-serif text-2xl font-bold text-[#17362c]">
              Obrigado pela sua compra!
            </h2>
            <p className="text-sm text-[#17362c]/80 max-w-md mx-auto">
              Seu pedido foi processado de ponta a ponta com confirmação no gateway
              simulado e o estoque foi atualizado.
            </p>
            <div className="pt-4">
              <Link
                href="/"
                className="inline-block bg-[#17362c] hover:bg-[#a84e31] text-[#f5f0e5] px-6 py-3 text-xs uppercase tracking-wider font-semibold transition-colors rounded-xs"
              >
                Voltar ao Catálogo de Cafés
              </Link>
            </div>
          </div>
        ) : (
          <div className="grid md:grid-cols-5 gap-8">
            {/* Seletor de Café (se desejar trocar) */}
            <div className="md:col-span-2 space-y-4">
              <h2 className="text-xs uppercase tracking-wider font-semibold text-[#17362c]/70">
                Produto Selecionado
              </h2>
              <div className="space-y-3">
                {products.map((p) => {
                  const isSelected = p.id === selectedProduct?.id;
                  return (
                    <button
                      key={p.id}
                      type="button"
                      onClick={() => {
                        setSelectedProductId(p.id);
                        resetCheckout();
                      }}
                      disabled={!p.isAvailable}
                      className={`w-full text-left p-3.5 border transition-all rounded-xs flex items-center gap-3 cursor-pointer ${
                        isSelected
                          ? "border-[#17362c] bg-white shadow-sm"
                          : "border-[#17362c]/15 bg-[#e6dfd0]/30 hover:border-[#17362c]/40"
                      } ${!p.isAvailable ? "opacity-50 cursor-not-allowed" : ""}`}
                    >
                      <img
                        src={p.imageUrl}
                        alt={p.name}
                        className="size-12 object-cover rounded-xs"
                      />
                      <div className="flex-1 min-w-0">
                        <div className="flex justify-between items-center">
                          <span className="font-serif font-bold text-sm truncate">
                            {p.name}
                          </span>
                          <span className="text-xs font-semibold">
                            R$ {p.price.toFixed(2)}
                          </span>
                        </div>
                        <span className="text-[10px] uppercase text-[#17362c]/60 block">
                          {p.stockQuantity === 0
                            ? "Esgotado"
                            : `${p.stockQuantity} un disponíveis`}
                        </span>
                      </div>
                    </button>
                  );
                })}
              </div>
            </div>

            {/* Formulário de Checkout */}
            <div className="md:col-span-3 bg-white border border-[#17362c]/10 p-6 md:p-8 rounded-xs shadow-xs">
              {selectedProduct ? (
                <CheckoutForm
                  product={selectedProduct}
                  onSubmit={handleProcessCheckout}
                  isSubmitting={isSubmitting}
                  onCancel={() => router.push("/")}
                />
              ) : (
                <div className="p-8 text-center">
                  <Spinner size="md" />
                </div>
              )}
            </div>
          </div>
        )}
      </main>

      <Footer />
    </div>
  );
}

export default function CheckoutPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen grid place-items-center bg-[#f5f0e5] text-[#17362c]">
          <Spinner size="lg" />
        </div>
      }
    >
      <CheckoutPageInner />
    </Suspense>
  );
}
