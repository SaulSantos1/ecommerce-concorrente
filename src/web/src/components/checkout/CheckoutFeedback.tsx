import {
  CheckoutErrorResponse,
  CheckoutSuccessResponse,
} from "@/types/checkout";

interface CheckoutFeedbackProps {
  successData: CheckoutSuccessResponse | null;
  errorData: CheckoutErrorResponse | null;
  onDismiss: () => void;
}

export function CheckoutFeedback({
  successData,
  errorData,
  onDismiss,
}: CheckoutFeedbackProps) {
  const formatMoney = (value: number) =>
    new Intl.NumberFormat("pt-BR", {
      style: "currency",
      currency: "BRL",
    }).format(value);

  if (successData) {
    return (
      <div className="mb-10 bg-emerald-50 border border-emerald-600/40 p-6 rounded-xs text-emerald-950 shadow-sm animate-fadeIn">
        <div className="flex items-start gap-4">
          <span className="grid size-10 place-items-center rounded-full bg-[#17362c] text-[#f5f0e5] shrink-0 text-lg font-bold">
            ✓
          </span>
          <div className="flex-1">
            <h3 className="font-serif text-2xl font-bold text-[#17362c]">
              Pedido confirmado! Obrigado pela sua compra.
            </h3>
            <p className="mt-1 text-sm text-[#17362c]/80">
              Seu microlote já foi separado na nossa torrefação e você receberá os detalhes de envio por e-mail.
            </p>
            <div className="mt-4 grid sm:grid-cols-3 gap-3 bg-white/80 p-3 rounded-xs text-xs border border-[#17362c]/15">
              <div>
                <span className="block text-[#17362c]/60 font-semibold uppercase text-[10px]">
                  Número do Pedido
                </span>
                <span className="font-mono font-semibold">
                  #{successData.orderId.slice(0, 8).toUpperCase()}
                </span>
              </div>
              <div>
                <span className="block text-[#17362c]/60 font-semibold uppercase text-[10px]">
                  Café Selecionado
                </span>
                <span className="font-semibold">{successData.productName}</span>
              </div>
              <div>
                <span className="block text-[#17362c]/60 font-semibold uppercase text-[10px]">
                  Total Pago
                </span>
                <span className="font-bold">
                  {formatMoney(successData.totalAmount)}
                </span>
              </div>
            </div>
            <button
              onClick={onDismiss}
              className="mt-4 text-xs font-semibold uppercase tracking-wider text-[#17362c] underline hover:opacity-75 cursor-pointer"
            >
              Continuar comprando
            </button>
          </div>
        </div>
      </div>
    );
  }

  if (errorData) {
    const isOutOfStock = errorData.code === "OUT_OF_STOCK";

    return (
      <div
        className={`mb-10 p-6 rounded-xs shadow-sm border animate-fadeIn ${
          isOutOfStock
            ? "bg-amber-50 border-amber-500/50 text-amber-950"
            : "bg-rose-50 border-rose-500/50 text-rose-950"
        }`}
      >
        <div className="flex items-start gap-4">
          <span
            className={`grid size-10 place-items-center rounded-full text-white shrink-0 text-lg font-bold ${
              isOutOfStock ? "bg-amber-600" : "bg-[#a84e31]"
            }`}
          >
            !
          </span>
          <div className="flex-1">
            <h3 className="font-serif text-2xl font-bold">
              {isOutOfStock
                ? "Este microlote acabou de esgotar"
                : "Não foi possível aprovar o pagamento"}
            </h3>
            <p className="mt-1 text-sm">
              {isOutOfStock
                ? "As últimas unidades deste lote foram adquiridas. Escolha outro café especial da nossa seleção."
                : "O pagamento não foi autorizado pela operadora. A unidade reservada já foi liberada de volta para a loja."}
            </p>
            <button
              onClick={onDismiss}
              className="mt-4 text-xs font-semibold uppercase tracking-wider underline cursor-pointer"
            >
              Voltar para a seleção
            </button>
          </div>
        </div>
      </div>
    );
  }

  return null;
}
