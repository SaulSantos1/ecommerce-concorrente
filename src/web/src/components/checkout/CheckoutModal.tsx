"use client";

import { Product } from "@/types/catalog";
import { CheckoutRequest } from "@/types/checkout";
import { CheckoutForm } from "./CheckoutForm";

interface CheckoutModalProps {
  product: Product | null;
  isOpen: boolean;
  onClose: () => void;
  onSubmit: (request: CheckoutRequest) => Promise<void>;
  isSubmitting: boolean;
}

export function CheckoutModal({
  product,
  isOpen,
  onClose,
  onSubmit,
  isSubmitting,
}: CheckoutModalProps) {
  if (!isOpen || !product) return null;

  return (
    <div className="fixed inset-0 z-50 bg-black/60 backdrop-blur-xs flex items-center justify-center p-4">
      <div className="bg-[#f5f0e5] max-w-lg w-full border border-[#17362c]/20 p-6 md:p-8 shadow-2xl animate-scaleUp rounded-xs">
        <div className="flex items-start justify-between border-b border-[#17362c]/10 pb-4 mb-6">
          <div>
            <p className="text-xs uppercase tracking-[0.2em] text-[#a84e31] font-semibold">
              Finalizar Pedido · Microlote Exclusivo
            </p>
            <h3 className="font-serif text-3xl mt-1 font-bold">
              {product.name}
            </h3>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="text-2xl leading-none text-[#17362c]/60 hover:text-[#17362c] cursor-pointer"
            disabled={isSubmitting}
            aria-label="Fechar modal"
          >
            &times;
          </button>
        </div>

        <CheckoutForm
          product={product}
          onSubmit={onSubmit}
          isSubmitting={isSubmitting}
          onCancel={onClose}
        />
      </div>
    </div>
  );
}
