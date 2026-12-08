import Link from "next/link";

interface HeaderProps {
  secureBadge?: boolean;
}

export function Header({ secureBadge = false }: HeaderProps) {
  return (
    <header className="border-b border-[#17362c]/10 bg-[#f5f0e5]/95 backdrop-blur sticky top-0 z-30">
      <div className="max-w-7xl mx-auto px-5 py-5 flex items-center justify-between">
        <Link href="/" className="flex items-center gap-3 group">
          <span className="grid size-9 place-items-center rounded-full border border-current transition-transform group-hover:scale-105">
            <svg
              className="size-5"
              fill="none"
              viewBox="0 0 24 24"
              stroke="currentColor"
              strokeWidth="1.5"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M7.5 17.5c5.5 0 9-3.4 9-10-5.5 0-9 3.4-9 10Zm0 0c1.2-3.3 3.4-5.8 6.4-7.4M7.5 17.5c-1.5-.9-2.4-2.3-2.8-4.1"
              />
            </svg>
          </span>
          <div>
            <span className="block font-serif text-2xl leading-none tracking-wide">
              Grupo Café
            </span>
            <span className="mt-0.5 block text-[9px] uppercase tracking-[0.28em] opacity-65">
              Torrefação Brasileira
            </span>
          </div>
        </Link>

        <div className="flex items-center gap-8">
          {secureBadge && (
            <div className="flex items-center gap-1.5 bg-emerald-100 text-emerald-900 border border-emerald-300 px-3 py-1 rounded-full text-xs font-semibold">
              <span>Compra 100% Segura</span>
            </div>
          )}

          <nav className="flex items-center gap-8 text-xs uppercase tracking-[0.18em]">
            <Link href="/#catalogo" className="hover:opacity-60 transition-opacity">
              Nossos cafés
            </Link>
            <Link href="/#historia" className="hover:opacity-60 transition-opacity">
              Nossa história
            </Link>
          </nav>
        </div>
      </div>
    </header>
  );
}
