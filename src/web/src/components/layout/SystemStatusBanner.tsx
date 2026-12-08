interface SystemStatusBannerProps {
  isBackendConnected: boolean | null;
  isLoading: boolean;
  onRefresh: () => void;
}

export function SystemStatusBanner({
  isBackendConnected,
  isLoading,
  onRefresh,
}: SystemStatusBannerProps) {
  return (
    <aside
      aria-label="Status do Sistema"
      className="bg-[#17362c] text-[#f5f0e5] text-xs py-2 px-5 border-b border-white/10"
    >
      <div className="max-w-7xl mx-auto flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <span className="font-semibold tracking-wider uppercase text-[10px] bg-[#a84e31] px-2 py-0.5 rounded text-white">
            Fatia 1
          </span>
          <span>Plataforma de Venda com Estoque Escasso · Checkout Síncrono</span>
        </div>
        <div className="flex items-center gap-4 text-[11px]">
          <span className="flex items-center gap-1.5">
            <span
              className={`inline-block size-2 rounded-full ${
                isBackendConnected
                  ? "bg-emerald-400"
                  : isBackendConnected === false
                  ? "bg-amber-400"
                  : "bg-gray-400"
              }`}
            />
            {isBackendConnected
              ? "Store API Conectada"
              : "Modo Demonstração (API Offline)"}
          </span>
          <button
            onClick={onRefresh}
            disabled={isLoading}
            className="underline hover:text-[#afbd9d] transition-colors cursor-pointer"
          >
            {isLoading ? "Atualizando..." : "Atualizar Estoque"}
          </button>
        </div>
      </div>
    </aside>
  );
}
