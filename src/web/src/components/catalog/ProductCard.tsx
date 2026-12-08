import { Product } from "@/types/catalog";
import { StockBadge } from "./StockBadge";

interface ProductCardProps {
  product: Product;
  lotIndex: number;
  onSelect: (product: Product) => void;
}

export function ProductCard({ product, lotIndex, onSelect }: ProductCardProps) {
  const formatMoney = (value: number) =>
    new Intl.NumberFormat("pt-BR", {
      style: "currency",
      currency: "BRL",
    }).format(value);

  const fallbackSvg = `data:image/svg+xml;utf8,${encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 800 1000"><rect width="800" height="1000" fill="#17362c"/><rect x="180" y="160" width="440" height="640" rx="18" fill="#f5f0e5" stroke="#a84e31" stroke-width="4"/><circle cx="400" cy="310" r="54" fill="#17362c"/><text x="400" y="420" text-anchor="middle" font-family="Georgia, serif" font-size="16" letter-spacing="5" fill="#a84e31" font-weight="bold">GRUPO CAFE · LOTE 0${lotIndex}</text><text x="400" y="485" text-anchor="middle" font-family="Georgia, serif" font-size="38" font-weight="bold" fill="#17362c">${product.name}</text><text x="400" y="545" text-anchor="middle" font-family="sans-serif" font-size="16" letter-spacing="3" fill="#17362c">${product.origin}</text><text x="400" y="615" text-anchor="middle" font-family="Georgia, serif" font-style="italic" font-size="20" fill="#17362c">${product.notes}</text></svg>`
  )}`;

  const imgSrc =
    product.imageUrl && !product.imageUrl.includes("images.unsplash.com")
      ? product.imageUrl
      : fallbackSvg;

  return (
    <article
      className={`bg-[#e6dfd0]/40 border border-[#17362c]/10 flex flex-col justify-between overflow-hidden transition-all duration-300 ${
        !product.isAvailable
          ? "opacity-75 grayscale-[20%]"
          : "hover:border-[#17362c]/30 hover:shadow-md"
      }`}
    >
      <div>
        {/* Imagem e Badges */}
        <div className="relative aspect-[4/5] overflow-hidden bg-[#e6dfd0]">
          <img
            src={imgSrc}
            alt={product.name}
            onError={(e) => {
              e.currentTarget.src = fallbackSvg;
            }}
            className="w-full h-full object-cover transition-transform duration-700 hover:scale-105"
          />
          <span className="absolute top-4 left-4 bg-[#f5f0e5]/95 text-[10px] uppercase tracking-widest px-3 py-1 font-medium backdrop-blur">
            Lote 0{lotIndex}
          </span>

          <div className="absolute bottom-4 left-4">
            <StockBadge stockQuantity={product.stockQuantity} />
          </div>
        </div>

        {/* Detalhes do Café */}
        <div className="p-6">
          <div className="flex items-start justify-between gap-4">
            <div>
              <h3 className="font-serif text-2xl font-bold">{product.name}</h3>
              <p className="text-[11px] uppercase tracking-wider text-[#17362c]/60 mt-1">
                {product.origin}
              </p>
            </div>
            <span className="text-lg font-semibold whitespace-nowrap">
              {formatMoney(product.price)}
            </span>
          </div>

          <p className="mt-4 text-sm italic text-[#17362c]/70 leading-relaxed">
            &ldquo;{product.notes}&rdquo;
          </p>
          <p className="mt-2 text-xs text-[#17362c]/80 line-clamp-2">
            {product.description}
          </p>
        </div>
      </div>

      {/* Ação de Compra */}
      <div className="p-6 pt-0">
        <button
          type="button"
          onClick={() => onSelect(product)}
          disabled={!product.isAvailable}
          className={`w-full py-3.5 px-4 text-xs uppercase tracking-[0.18em] font-semibold transition-colors flex items-center justify-center gap-2 ${
            product.isAvailable
              ? "bg-[#17362c] hover:bg-[#a84e31] text-[#f5f0e5] cursor-pointer"
              : "bg-gray-300 text-gray-500 cursor-not-allowed"
          }`}
        >
          {product.isAvailable ? (
            <>
              <span>Comprar 1 unidade</span>
              <span>→</span>
            </>
          ) : (
            <span>Indisponível (Esgotado)</span>
          )}
        </button>
      </div>
    </article>
  );
}
