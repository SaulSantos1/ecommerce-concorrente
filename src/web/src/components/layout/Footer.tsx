export function Footer() {
  return (
    <footer className="bg-[#17362c] text-[#f5f0e5] py-12 px-5 border-t border-white/10 text-xs">
      <div className="max-w-7xl mx-auto flex flex-col md:flex-row items-start md:items-end justify-between gap-6">
        <div>
          <span className="block font-serif text-2xl leading-none tracking-wide">
            Grupo Café
          </span>
          <span className="mt-1 block text-[9px] uppercase tracking-[0.28em] opacity-60">
            Torrefação Brasileira de Microlotes
          </span>
        </div>
        <div className="text-xs leading-6 text-[#f5f0e5]/60 md:text-right">
          <p>Feito com calma no Brasil.</p>
          <p>© 2026 Grupo Café. Todos os direitos reservados.</p>
        </div>
      </div>
    </footer>
  );
}
