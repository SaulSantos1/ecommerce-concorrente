"use client";

import { useState } from "react";
import { Header } from "@/components/layout/Header";
import { Footer } from "@/components/layout/Footer";
import { API_CONFIG } from "@/services/api";

interface ReconciliationItemDto {
  id: string;
  orderId?: string | null;
  transactionId?: string | null;
  category: string;
  storeStatus?: string | null;
  gatewayStatus?: string | null;
  storeAmount?: number | null;
  gatewayAmount?: number | null;
  isDiscrepancy: boolean;
  treatmentStatus: string;
  description: string;
}

interface ReconciliationReportDto {
  id: string;
  settlementDate: string;
  fileName: string;
  fileHash: string;
  totalFileRecords: number;
  totalStoreOrders: number;
  matchedCount: number;
  missingInStoreCount: number;
  missingInFileCount: number;
  amountMismatchCount: number;
  statusMismatchCount: number;
  pendingDiscrepanciesCount: number;
  isIdempotentReplay: boolean;
  items: ReconciliationItemDto[];
}

export default function ReconciliationPage() {
  const [csvContent, setCsvContent] = useState<string>("");
  const [scopedOrderIds, setScopedOrderIds] = useState<string[] | null>(null);
  const [report, setReport] = useState<ReconciliationReportDto | null>(null);
  const [isLoading, setIsLoading] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const handleRunDemoScenario = async () => {
    setIsLoading(true);
    setErrorMsg(null);
    try {
      const res = await fetch(`${API_CONFIG.baseUrl}/api/reconciliation/demo-scenario`, {
        method: "POST",
      });
      if (!res.ok) {
        throw new Error("Falha ao executar o cenário demonstrativo de conciliação.");
      }
      const data = await res.json();
      setCsvContent(data.csvGenerated || "");
      setScopedOrderIds(data.scopedStoreOrderIds || null);
      setReport(data.report);
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "Erro ao conectar com a Store.API.");
    } finally {
      setIsLoading(false);
    }
  };

  const handleReprocessSameFile = async () => {
    if (!csvContent.trim()) return;
    setIsLoading(true);
    setErrorMsg(null);
    try {
      const res = await fetch(`${API_CONFIG.baseUrl}/api/reconciliation/import`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          csvContent,
          fileName: report?.fileName || "gateway_settlement.csv",
          scopedStoreOrderIds: scopedOrderIds,
        }),
      });
      if (!res.ok) {
        throw new Error("Falha ao importar o arquivo CSV.");
      }
      const data = (await res.json()) as ReconciliationReportDto;
      setReport(data);
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "Erro ao reprocessar arquivo.");
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <div className="min-h-screen flex flex-col bg-[#f5f0e5] text-[#17362c]">
      <Header />

      <main className="flex-1 max-w-7xl w-full mx-auto px-5 py-10 space-y-8">
        <div className="border-b border-[#17362c]/15 pb-6 flex flex-col md:flex-row md:items-end justify-between gap-4">
          <div>
            <span className="text-xs uppercase tracking-[0.2em] text-[#a84e31] font-semibold">
              Fatia 5 · OE5 · RF05 · RN08
            </span>
            <h1 className="font-serif text-3xl md:text-4xl mt-1">
              Conciliação Diária por Arquivo (ETL)
            </h1>
            <p className="text-sm opacity-80 mt-2 max-w-3xl">
              Importação do arquivo diário CSV do Gateway de Pagamentos, cruzamento com a base
              transacional do PostgreSQL, classificação nas 5 categorias previstas e geração de
              pendências sem alteração automática de estado (<code className="font-mono">RN08</code>).
            </p>
          </div>

          <div className="flex flex-wrap gap-3">
            <button
              type="button"
              onClick={handleRunDemoScenario}
              disabled={isLoading}
              className="px-4 py-2.5 bg-[#a84e31] hover:bg-[#8d4027] text-white text-xs uppercase tracking-wider font-semibold rounded-xs cursor-pointer disabled:opacity-60"
            >
              {isLoading ? "Processando..." : "1. Gerar e Conciliar Cenário Completo (5 Categorias)"}
            </button>

            {csvContent && (
              <button
                type="button"
                onClick={handleReprocessSameFile}
                disabled={isLoading}
                className="px-4 py-2.5 bg-[#17362c] hover:bg-[#17362c]/90 text-white text-xs uppercase tracking-wider font-semibold rounded-xs cursor-pointer disabled:opacity-60"
              >
                2. Reprocessar Mesmo Arquivo (Testar Idempotência RF05)
              </button>
            )}
          </div>
        </div>

        {errorMsg && (
          <div className="p-4 bg-red-100 border border-red-300 text-red-900 text-sm rounded-xs">
            {errorMsg}
          </div>
        )}

        {/* Editor / Visualizador do Arquivo CSV do Gateway */}
        <div className="bg-white/70 border border-[#17362c]/15 p-5 rounded-xs space-y-3">
          <div className="flex items-center justify-between">
            <label className="text-xs uppercase tracking-wider font-semibold">
              Arquivo Diário de Transações do Gateway (CSV)
            </label>
            {report && (
              <span className="text-xs font-mono opacity-75">
                SHA-256: {report.fileHash.slice(0, 24)}...
              </span>
            )}
          </div>
          <textarea
            rows={5}
            value={csvContent}
            onChange={(e) => setCsvContent(e.target.value)}
            placeholder="Clique em 'Gerar e Conciliar Cenário Completo' ou cole o conteúdo CSV (TransactionId,OrderId,PaymentMethod,Amount,Status,ProcessedAt)..."
            className="w-full font-mono text-xs bg-white border border-[#17362c]/20 p-3 rounded-xs focus:outline-none focus:border-[#17362c]"
          />
        </div>

        {report && (
          <div className="space-y-6">
            {report.isIdempotentReplay && (
              <div className="p-3 bg-emerald-100 border border-emerald-400 text-emerald-950 text-xs font-medium rounded-xs">
                ✓ <strong>Reprocessamento Idempotente (RF05 / RNF06):</strong> O hash SHA-256 deste
                arquivo já constava na base. O relatório original foi retornado sem duplicar nenhum
                registro ou pendência!
              </div>
            )}

            {/* Cards das 5 Categorias do RF05 */}
            <div className="grid grid-cols-2 md:grid-cols-5 gap-4">
              <div className="bg-emerald-50 border border-emerald-300 p-4 rounded-xs">
                <span className="text-[11px] uppercase tracking-wider font-semibold text-emerald-900">
                  1. Conciliado (Matched)
                </span>
                <p className="text-2xl font-serif font-bold text-emerald-900 mt-1">
                  {report.matchedCount}
                </p>
              </div>

              <div className="bg-amber-50 border border-amber-300 p-4 rounded-xs">
                <span className="text-[11px] uppercase tracking-wider font-semibold text-amber-900">
                  2. Ausente na Base
                </span>
                <p className="text-2xl font-serif font-bold text-amber-900 mt-1">
                  {report.missingInStoreCount}
                </p>
              </div>

              <div className="bg-amber-50 border border-amber-300 p-4 rounded-xs">
                <span className="text-[11px] uppercase tracking-wider font-semibold text-amber-900">
                  3. Ausente no Arquivo
                </span>
                <p className="text-2xl font-serif font-bold text-amber-900 mt-1">
                  {report.missingInFileCount}
                </p>
              </div>

              <div className="bg-red-50 border border-red-300 p-4 rounded-xs">
                <span className="text-[11px] uppercase tracking-wider font-semibold text-red-900">
                  4. Valor Divergente
                </span>
                <p className="text-2xl font-serif font-bold text-red-900 mt-1">
                  {report.amountMismatchCount}
                </p>
              </div>

              <div className="bg-red-50 border border-red-300 p-4 rounded-xs">
                <span className="text-[11px] uppercase tracking-wider font-semibold text-red-900">
                  5. Situação Divergente
                </span>
                <p className="text-2xl font-serif font-bold text-red-900 mt-1">
                  {report.statusMismatchCount}
                </p>
              </div>
            </div>

            {/* Tabela Detalhada dos Registros e Pendências RN08 */}
            <div className="bg-white/80 border border-[#17362c]/15 rounded-xs overflow-x-auto">
              <table className="w-full text-left text-xs">
                <thead className="bg-[#17362c] text-white uppercase tracking-wider text-[11px]">
                  <tr>
                    <th className="p-3">Categoria (RF05)</th>
                    <th className="p-3">Pedido / Transação</th>
                    <th className="p-3">Loja (Status / Valor)</th>
                    <th className="p-3">Gateway (Status / Valor)</th>
                    <th className="p-3">Tratamento (RN08)</th>
                    <th className="p-3">Diagnóstico</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[#17362c]/10">
                  {report.items.map((item) => (
                    <tr key={item.id} className="hover:bg-black/5">
                      <td className="p-3 font-semibold">{item.category}</td>
                      <td className="p-3 font-mono">
                        <div>{item.orderId ? `${item.orderId.slice(0, 8)}...` : "—"}</div>
                        <div className="opacity-70">{item.transactionId || "Sem TxId"}</div>
                      </td>
                      <td className="p-3">
                        {item.storeStatus || "Ausente"} ·{" "}
                        {item.storeAmount != null ? `R$ ${item.storeAmount.toFixed(2)}` : "—"}
                      </td>
                      <td className="p-3">
                        {item.gatewayStatus || "Ausente"} ·{" "}
                        {item.gatewayAmount != null ? `R$ ${item.gatewayAmount.toFixed(2)}` : "—"}
                      </td>
                      <td className="p-3">
                        <span
                          className={`px-2 py-0.5 rounded font-semibold ${
                            item.isDiscrepancy
                              ? "bg-amber-200 text-amber-950"
                              : "bg-emerald-200 text-emerald-950"
                          }`}
                        >
                          {item.treatmentStatus}
                        </span>
                      </td>
                      <td className="p-3 max-w-md">{item.description}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </main>

      <Footer />
    </div>
  );
}
