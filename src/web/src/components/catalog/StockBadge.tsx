import { getStockLevel } from "@/types/catalog";

interface StockBadgeProps {
  stockQuantity: number;
}

export function StockBadge({ stockQuantity }: StockBadgeProps) {
  const level = getStockLevel(stockQuantity);

  if (level === "out_of_stock") {
    return (
      <span className="px-3 py-1 text-[11px] font-semibold uppercase tracking-wider rounded-sm shadow-sm bg-[#a84e31] text-white">
        Esgotado (0 un)
      </span>
    );
  }

  if (level === "low_stock") {
    return (
      <span className="px-3 py-1 text-[11px] font-semibold uppercase tracking-wider rounded-sm shadow-sm bg-amber-600 text-white animate-pulse">
        Últimas {stockQuantity} {stockQuantity === 1 ? "unidade" : "unidades"}!
      </span>
    );
  }

  return (
    <span className="px-3 py-1 text-[11px] font-semibold uppercase tracking-wider rounded-sm shadow-sm bg-[#17362c] text-[#f5f0e5]">
      Disponível ({stockQuantity} un)
    </span>
  );
}
