import { Product } from "@/types/catalog";

interface OrderSummaryProps {
  product: Product;
}

export function OrderSummary({ product }: OrderSummaryProps) {
  const formatMoney = (value: number) =>
    new Intl.NumberFormat("pt-BR", {
      style: "currency",
      currency: "BRL",
    }).format(value);

  return (
    <div className="bg-[#e6dfd0]/60 p-4 border border-[#17362c]/10 text-xs space-y-2 rounded-xs">
      <div className="flex justify-between items-center pb-2 border-b border-[#17362c]/10">
        <span className="font-semibold text-sm">{product.name}</span>
        <span className="text-xs text-[#17362c]/70">{product.origin}</span>
      </div>
      <div className="flex justify-between">
        <span>Quantidade:</span>
        <span className="font-semibold text-[#a84e31]">
          1 pacote (250g) · Edição Limitada
        </span>
      </div>
      <div className="flex justify-between">
        <span>Disponibilidade do lote:</span>
        <span className="font-semibold">{product.stockQuantity} unidades</span>
      </div>
      <div className="flex justify-between text-sm font-semibold border-t border-[#17362c]/10 pt-2">
        <span>Total:</span>
        <span className="text-base">{formatMoney(product.price)}</span>
      </div>
    </div>
  );
}
