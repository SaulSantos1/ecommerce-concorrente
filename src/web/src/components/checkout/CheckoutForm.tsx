"use client";

import { useState } from "react";
import { Product } from "@/types/catalog";
import { CheckoutRequest, PaymentMethodType } from "@/types/checkout";
import { OrderSummary } from "./OrderSummary";
import { Spinner } from "../ui/Spinner";

interface CheckoutFormProps {
  product: Product;
  onSubmit: (request: CheckoutRequest) => Promise<void>;
  isSubmitting: boolean;
  onCancel?: () => void;
}

const PAYMENT_TOKENS: Record<PaymentMethodType, string> = {
  Card: "tok_card_visa",
  Pix: "tok_pix_instant",
  Boleto: "tok_boleto_br",
};

export function CheckoutForm({
  product,
  onSubmit,
  isSubmitting,
  onCancel,
}: CheckoutFormProps) {
  const [customerName, setCustomerName] = useState("Saul Santos");
  const [customerEmail, setCustomerEmail] = useState("saulmarinho@example.com.br");
  const [paymentMethod, setPaymentMethod] = useState<PaymentMethodType>("Card");

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;

    await onSubmit({
      productId: product.id,
      customerName: customerName.trim(),
      customerEmail: customerEmail.trim(),
      paymentMethod,
      paymentToken: PAYMENT_TOKENS[paymentMethod],
    });
  };

  return (
    <form onSubmit={handleSubmit} className="space-y-4">
      <OrderSummary product={product} />

      <div>
        <label className="block text-xs uppercase tracking-wider font-semibold mb-1">
          Nome Completo
        </label>
        <input
          type="text"
          required
          value={customerName}
          onChange={(e) => setCustomerName(e.target.value)}
          className="w-full bg-white border border-[#17362c]/20 px-3 py-2.5 text-sm focus:outline-none focus:border-[#17362c] rounded-xs"
          placeholder="Seu nome completo"
          disabled={isSubmitting}
        />
      </div>

      <div>
        <label className="block text-xs uppercase tracking-wider font-semibold mb-1">
          E-mail para Receber a Confirmação
        </label>
        <input
          type="email"
          required
          value={customerEmail}
          onChange={(e) => setCustomerEmail(e.target.value)}
          className="w-full bg-white border border-[#17362c]/20 px-3 py-2.5 text-sm focus:outline-none focus:border-[#17362c] rounded-xs"
          placeholder="seu@email.com"
          disabled={isSubmitting}
        />
      </div>

      <div>
        <label className="block text-xs uppercase tracking-wider font-semibold mb-1.5">
          Forma de Pagamento
        </label>
        <div className="grid grid-cols-3 gap-2">
          {(["Card", "Pix", "Boleto"] as PaymentMethodType[]).map((method) => {
            const active = paymentMethod === method;
            const label =
              method === "Card"
                ? "Cartão"
                : method === "Pix"
                  ? "PIX"
                  : "Boleto";
            return (
              <button
                key={method}
                type="button"
                disabled={isSubmitting}
                onClick={() => setPaymentMethod(method)}
                className={`py-2.5 px-3 border text-xs uppercase tracking-wider font-semibold transition-colors cursor-pointer rounded-xs ${
                  active
                    ? "bg-[#17362c] text-white border-[#17362c]"
                    : "bg-white text-[#17362c] border-[#17362c]/25 hover:bg-black/5"
                }`}
              >
                {label}
              </button>
            );
          })}
        </div>
      </div>

      <div className="pt-3 flex gap-3">
        {onCancel && (
          <button
            type="button"
            onClick={onCancel}
            disabled={isSubmitting}
            className="flex-1 py-3 px-4 border border-[#17362c]/30 text-xs uppercase tracking-wider font-medium hover:bg-black/5 transition-colors cursor-pointer rounded-xs"
          >
            Voltar
          </button>
        )}
        <button
          type="submit"
          disabled={isSubmitting || !product.isAvailable}
          className="flex-1 py-3 px-4 bg-[#a84e31] hover:bg-[#8d4027] text-white text-xs uppercase tracking-wider font-semibold transition-colors flex items-center justify-center gap-2 cursor-pointer disabled:opacity-60 rounded-xs"
        >
          {isSubmitting ? (
            <>
              <Spinner size="sm" />
              <span>Finalizando...</span>
            </>
          ) : (
            <span>Finalizar Compra</span>
          )}
        </button>
      </div>
    </form>
  );
}
