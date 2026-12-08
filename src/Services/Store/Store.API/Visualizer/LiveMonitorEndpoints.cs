namespace Store.API.Visualizer;

using System.Text;

public static class LiveMonitorEndpoints
{
    public static void MapLiveMonitorEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/monitor", () => Results.Content(HtmlContent, "text/html; charset=utf-8"))
           .ExcludeFromDescription();
    }

    public const string HtmlContent = """
<!DOCTYPE html>
<html lang="pt-BR">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Monitor Ao Vivo do Fluxo Arquitetural — Grupo Café (Porta 3005)</title>
  <script src="https://cdn.tailwindcss.com"></script>
  <style>
    @keyframes pulseGlow {
      0%, 100% { box-shadow: 0 0 0 0 rgba(245, 158, 11, 0.45); }
      50% { box-shadow: 0 0 0 8px rgba(245, 158, 11, 0); }
    }
    .active-stage {
      animation: pulseGlow 1.2s infinite;
    }
    .step-dot {
      transition: all 0.25s ease;
    }
  </style>
</head>
<body class="bg-slate-950 text-slate-100 min-h-screen font-sans selection:bg-emerald-500 selection:text-slate-950">

  <!-- TOP HEADER & CONTROLS -->
  <header class="border-b border-slate-800 bg-slate-900/90 backdrop-blur sticky top-0 z-40">
    <div class="max-w-[1600px] mx-auto px-5 py-3 flex flex-wrap items-center justify-between gap-4">
      <div class="flex items-center gap-3">
        <span class="inline-flex items-center justify-center w-9 h-9 rounded-lg bg-emerald-500/15 border border-emerald-500/40 text-emerald-400 font-bold">
          ⚡
        </span>
        <div>
          <div class="flex items-center gap-2">
            <h1 class="text-base md:text-lg font-bold tracking-tight text-white">
              Visualizador em Tempo Real da Arquitetura — Grupo Café
            </h1>
            <span class="px-2 py-0.5 text-[10px] font-mono uppercase rounded bg-emerald-500/20 text-emerald-300 border border-emerald-500/30">
              LIVE · Polling 250ms
            </span>
          </div>
          <p class="text-xs text-slate-400">
            Escuta todos os pedidos feitos na Loja (<a href="http://localhost:3000" target="_blank" class="text-amber-400 underline">localhost:3000</a>) ou disparados em massa pelos controles abaixo
          </p>
        </div>
      </div>

      <!-- SELETOR DE MODO DIDÁTICO (CÂMERA LENTA PARA AULA) -->
      <div class="flex flex-wrap items-center gap-2">
        <div class="flex items-center bg-slate-950 border border-slate-800 rounded-lg p-1 text-xs">
          <button id="btnSlowMo" onclick="setPacing(750)" class="px-3 py-1.5 rounded-md font-semibold transition cursor-pointer bg-amber-500 text-slate-950">
            🎬 Modo Aula (Câmera Lenta 750ms)
          </button>
          <button id="btnFastMo" onclick="setPacing(0)" class="px-3 py-1.5 rounded-md font-semibold transition cursor-pointer text-slate-300 hover:text-white">
            🚀 Velocidade Real (Instantânea)
          </button>
        </div>

        <select id="productSelect" class="bg-slate-950 border border-slate-700 text-xs rounded-lg px-3 py-2 text-slate-200 focus:outline-none focus:border-emerald-500">
          <option value="11111111-1111-1111-1111-111111111111">Café: Serra do Caparaó (R$ 48)</option>
          <option value="22222222-2222-2222-2222-222222222222">Café: Mantiqueira (R$ 52)</option>
          <option value="33333333-3333-3333-3333-333333333333">Café: Chapada Diamantina (R$ 56)</option>
        </select>
      </div>
    </div>

    <!-- BARRA DE DISPARO EM MASSA PARA APRESENTAÇÃO -->
    <div class="bg-slate-900/60 border-t border-slate-800/80">
      <div class="max-w-[1600px] mx-auto px-5 py-2.5 flex flex-wrap items-center justify-between gap-3">
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-[11px] uppercase tracking-wider font-semibold text-slate-400 mr-1">
            Disparar na Aula:
          </span>

          <button onclick="fireSingleOrder(false)" class="px-3 py-1.5 rounded bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-semibold transition cursor-pointer shadow">
            🛒 +1 Pedido Aprovado
          </button>

          <button onclick="fireSingleOrder(true)" class="px-3 py-1.5 rounded bg-amber-600 hover:bg-amber-500 text-white text-xs font-semibold transition cursor-pointer shadow">
            💳 +1 Pedido com Cartão Recusado (RN06)
          </button>

          <button onclick="fireFlashSaleBurst(20, 6, false)" class="px-3.5 py-1.5 rounded bg-indigo-600 hover:bg-indigo-500 text-white text-xs font-bold transition cursor-pointer shadow-lg border border-indigo-400/30">
            ⚡ Rajada Flash Sale: 20 Compradores Simultâneos p/ 6 Cafés (RN01)
          </button>

          <button onclick="fireFlashSaleBurst(14, 5, true)" class="px-3.5 py-1.5 rounded bg-purple-600 hover:bg-purple-500 text-white text-xs font-semibold transition cursor-pointer shadow border border-purple-400/30">
            🔥 Rajada Mista: 14 Compradores (Com Recusas e Compensação RN06)
          </button>

          <button onclick="fireIdempotencyBurst()" class="px-3 py-1.5 rounded bg-cyan-700 hover:bg-cyan-600 text-white text-xs font-semibold transition cursor-pointer">
            🔁 5 Cliques Duplos Simultâneos (Mesma Idempotency-Key RN07)
          </button>
        </div>

        <div class="flex items-center gap-2">
          <button onclick="resetSelectedProduct(10)" class="px-3 py-1.5 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 text-xs font-medium border border-slate-700 cursor-pointer">
            🔄 Resetar Estoque (10 un.)
          </button>
        </div>
      </div>
    </div>
  </header>

  <main class="max-w-[1600px] mx-auto px-5 py-5 space-y-5">

    <!-- BANNER DE FEEDBACK DA ÚLTIMA AÇÃO DISPARADA -->
    <div id="actionBanner" class="hidden px-4 py-2.5 rounded-lg border text-xs font-mono flex items-center justify-between"></div>

    <!-- 1. DIAGRAMA DE ARQUITETURA VIVO (5 ESTÁGIOS EM TEMPO REAL) -->
    <section class="grid grid-cols-1 lg:grid-cols-5 gap-3">
      <!-- ESTÁGIO 1: BORDA HTTP -->
      <div id="stageHttp" class="bg-slate-900 border border-slate-800 rounded-xl p-4 flex flex-col justify-between">
        <div>
          <div class="flex items-center justify-between text-xs text-slate-400 font-mono">
            <span>ESTÁGIO 1 · BORDA HTTP</span>
            <span class="px-1.5 py-0.5 rounded bg-slate-800 text-emerald-400">202 Accepted</span>
          </div>
          <h2 class="text-sm font-bold text-white mt-1">POST /api/checkout/async</h2>
          <p class="text-[11px] text-slate-400 mt-1">
            Valida <code class="text-cyan-300">Idempotency-Key</code> (RN07), propaga <code class="text-cyan-300">X-Correlation-Id</code> (RNF13) e grava CTE atômica.
          </p>
        </div>
        <div class="mt-4 pt-3 border-t border-slate-800/80 flex items-baseline justify-between">
          <span class="text-xs text-slate-400">Requisições recebidas:</span>
          <span id="metricHttpAttempts" class="text-2xl font-mono font-bold text-white">0</span>
        </div>
      </div>

      <!-- ESTÁGIO 2: TRANSACTIONAL OUTBOX -->
      <div id="stageOutbox" class="bg-slate-900 border border-slate-800 rounded-xl p-4 flex flex-col justify-between">
        <div>
          <div class="flex items-center justify-between text-xs text-slate-400 font-mono">
            <span>ESTÁGIO 2 · OUTBOX (OE2)</span>
            <span class="px-1.5 py-0.5 rounded bg-slate-800 text-amber-300">SKIP LOCKED</span>
          </div>
          <h2 class="text-sm font-bold text-white mt-1">Tabela outbox_messages</h2>
          <p class="text-[11px] text-slate-400 mt-1">
            Salva na mesma transação SQL do pedido (<code class="text-amber-300">Created v1</code>). Zero perda de eventos (RNF07).
          </p>
        </div>
        <div class="mt-4 pt-3 border-t border-slate-800/80 grid grid-cols-2 gap-2">
          <div>
            <span class="block text-[10px] uppercase text-slate-400">Na Fila Outbox</span>
            <span id="metricOutboxPending" class="text-2xl font-mono font-bold text-amber-400">0</span>
          </div>
          <div class="text-right">
            <span class="block text-[10px] uppercase text-slate-400">Publicados</span>
            <span id="metricOutboxPublished" class="text-2xl font-mono font-bold text-emerald-400">0</span>
          </div>
        </div>
      </div>

      <!-- ESTÁGIO 3: RABBITMQ 4 FILAS PARTICIONADAS -->
      <div id="stageRabbit" class="bg-slate-900 border border-slate-800 rounded-xl p-4 flex flex-col justify-between">
        <div>
          <div class="flex items-center justify-between text-xs text-slate-400 font-mono">
            <span>ESTÁGIO 3 · RABBITMQ (OE1)</span>
            <span class="px-1.5 py-0.5 rounded bg-slate-800 text-indigo-300">Hash FNV-1a</span>
          </div>
          <h2 class="text-sm font-bold text-white mt-1">4 Partições por Produto</h2>
          <p class="text-[11px] text-slate-400 mt-1">
            <code class="text-indigo-300">x-single-active-consumer</code> serializa a reserva por café sem contenção de lock.
          </p>
        </div>
        <div id="partitionsGrid" class="mt-3 pt-2 border-t border-slate-800/80 grid grid-cols-4 gap-1.5 text-center font-mono text-xs">
          <!-- Preenchido via JS -->
        </div>
      </div>

      <!-- ESTÁGIO 4: RESERVA SQL + GATEWAY DE PAGAMENTO -->
      <div id="stageGateway" class="bg-slate-900 border border-slate-800 rounded-xl p-4 flex flex-col justify-between">
        <div>
          <div class="flex items-center justify-between text-xs text-slate-400 font-mono">
            <span>ESTÁGIO 4 · GATEWAY (150ms)</span>
            <span id="badgeCircuitBreaker" class="px-1.5 py-0.5 rounded bg-emerald-500/20 text-emerald-300">CB: Closed</span>
          </div>
          <h2 class="text-sm font-bold text-white mt-1">Reserva (v2) + Cobrança</h2>
          <p class="text-[11px] text-slate-400 mt-1">
            Reserva atômica no Postgres (<code class="text-amber-300">StockReserved v2</code>) e chamada ao Gateway externo em paralelo.
          </p>
        </div>
        <div class="mt-4 pt-3 border-t border-slate-800/80 flex items-baseline justify-between">
          <span class="text-xs text-slate-400">Pagamentos em voo agora:</span>
          <span id="metricInFlight" class="text-2xl font-mono font-bold text-sky-400">0</span>
        </div>
      </div>

      <!-- ESTÁGIO 5: DESFECHO & INVARIANTE RN01 -->
      <div class="bg-slate-900 border border-slate-800 rounded-xl p-4 flex flex-col justify-between">
        <div>
          <div class="flex items-center justify-between text-xs text-slate-400 font-mono">
            <span>ESTÁGIO 5 · CONVERGÊNCIA</span>
            <span id="badgeGlobalInvariant" class="px-1.5 py-0.5 rounded bg-emerald-500/20 text-emerald-300 font-bold">RN01: 100% ÍNTEGRA</span>
          </div>
          <h2 class="text-sm font-bold text-white mt-1">Estado Terminal (v4 / v2)</h2>
          <p class="text-[11px] text-slate-400 mt-1">
            Confirmação (<code class="text-emerald-300">Confirmed</code>), Compensação (<code class="text-amber-300">Released</code>) ou Esgotado (<code class="text-rose-400">OutOfStock</code>).
          </p>
        </div>
        <div class="mt-4 pt-3 border-t border-slate-800/80 grid grid-cols-3 gap-1 text-center font-mono">
          <div>
            <span class="block text-[10px] text-emerald-400">Confirmed</span>
            <span id="totalConfirmed" class="text-lg font-bold text-emerald-400">0</span>
          </div>
          <div>
            <span class="block text-[10px] text-amber-400">Released</span>
            <span id="totalReleased" class="text-lg font-bold text-amber-400">0</span>
          </div>
          <div>
            <span class="block text-[10px] text-rose-400">OutOfStock</span>
            <span id="totalRejected" class="text-lg font-bold text-rose-400">0</span>
          </div>
        </div>
      </div>
    </section>

    <!-- 2. PAINEL DE ESTOQUE E INVARIANTE MATEMÁTICA RN01 POR PRODUTO -->
    <section id="productsContainer" class="grid grid-cols-1 md:grid-cols-3 gap-4">
      <!-- Renderizado dinamicamente -->
    </section>

    <!-- 3. RASTREAMENTO AO VIVO DE CADA PEDIDO ATRAVESSANDO AS ETAPAS -->
    <section class="bg-slate-900 border border-slate-800 rounded-xl overflow-hidden">
      <div class="px-5 py-3.5 border-b border-slate-800 flex flex-wrap items-center justify-between gap-2">
        <div>
          <h3 class="text-sm font-bold text-white">
            Fluxo em Tempo Real dos Pedidos (Pipeline Passo a Passo da Máquina de Estados — RN04 / RN05)
          </h3>
          <p class="text-xs text-slate-400">
            Acompanhe cada pedido atravessando: <span class="text-slate-200 font-mono">1. Created (v1) ➔ 2. Partição RabbitMQ (p0..p3) ➔ 3. StockReserved (v2) ➔ 4. Estado Terminal</span>
          </p>
        </div>
        <span id="ordersCountBadge" class="text-xs font-mono px-2.5 py-1 rounded bg-slate-800 text-slate-300">
          0 pedidos recentes
        </span>
      </div>

      <div class="overflow-x-auto">
        <table class="w-full text-left text-xs">
          <thead class="bg-slate-950/80 text-slate-400 uppercase font-mono text-[11px]">
            <tr>
              <th class="py-2.5 px-4">Pedido / Comprador</th>
              <th class="py-2.5 px-3">Café & Partição</th>
              <th class="py-2.5 px-3">Meio / Token (RNF16)</th>
              <th class="py-2.5 px-4">Progresso na Máquina de Estados (Ao Vivo)</th>
              <th class="py-2.5 px-3">Status / Versão</th>
              <th class="py-2.5 px-4">Detalhe / Compensação</th>
            </tr>
          </thead>
          <tbody id="ordersTableBody" class="divide-y divide-slate-800/70 font-mono">
            <!-- Renderizado a cada 250ms -->
          </tbody>
        </table>
      </div>
    </section>
  </main>

  <script>
    const API_BASE = window.location.origin;
    let currentSlowMoMs = 750;

    async function initVisualizer() {
      // Ativar câmera lenta didática por padrão ao abrir o visualizador para facilitar a aula
      await setPacing(750);
      pollLiveFlow();
      setInterval(pollLiveFlow, 250);
    }

    async function setPacing(ms) {
      currentSlowMoMs = ms;
      const btnSlow = document.getElementById('btnSlowMo');
      const btnFast = document.getElementById('btnFastMo');
      if (ms > 0) {
        btnSlow.className = "px-3 py-1.5 rounded-md font-semibold transition cursor-pointer bg-amber-500 text-slate-950";
        btnFast.className = "px-3 py-1.5 rounded-md font-semibold transition cursor-pointer text-slate-300 hover:text-white";
      } else {
        btnFast.className = "px-3 py-1.5 rounded-md font-semibold transition cursor-pointer bg-emerald-500 text-slate-950";
        btnSlow.className = "px-3 py-1.5 rounded-md font-semibold transition cursor-pointer text-slate-300 hover:text-white";
      }

      await fetch(`${API_BASE}/api/diagnostics/pacing`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ slowMoDelayMs: ms })
      });
    }

    function showBanner(text, color = 'emerald') {
      const el = document.getElementById('actionBanner');
      const colors = {
        emerald: 'bg-emerald-950/90 border-emerald-500/50 text-emerald-200',
        indigo: 'bg-indigo-950/90 border-indigo-500/50 text-indigo-200',
        amber: 'bg-amber-950/90 border-amber-500/50 text-amber-200',
        cyan: 'bg-cyan-950/90 border-cyan-500/50 text-cyan-200'
      };
      el.className = `px-4 py-2.5 rounded-lg border text-xs font-mono flex items-center justify-between ${colors[color] || colors.emerald}`;
      el.innerHTML = `<span>${text}</span><span class="opacity-70">${new Date().toLocaleTimeString()}</span>`;
    }

    async function resetSelectedProduct(stock) {
      const productId = document.getElementById('productSelect').value;
      const selectEl = document.getElementById('productSelect');
      const productName = selectEl.options[selectEl.selectedIndex].text.split('(')[0].replace('Café:', '').trim();

      await fetch(`${API_BASE}/api/diagnostics/reset-product`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ productId, initialStock: stock, name: productName })
      });
      showBanner(`🔄 Estoque de '${productName}' resetado para ${stock} unidades e histórico limpo!`, 'amber');
      await pollLiveFlow();
    }

    async function fireSingleOrder(shouldReject) {
      const productId = document.getElementById('productSelect').value;
      const methods = ['Pix', 'Card', 'Boleto'];
      const method = methods[Math.floor(Math.random() * methods.length)];
      const randId = Math.floor(Math.random() * 900 + 100);
      const name = shouldReject ? `Saul Santos #${randId} (Recusa)` : `Saul Santos #${randId}`;
      const email = shouldReject ? `recusa.${randId}@example.com.br` : `saulmarinho+${randId}@example.com.br`;

      showBanner(`🛒 Enviando 1 pedido (${method}) para ${name}...`, shouldReject ? 'amber' : 'emerald');

      await fetch(`${API_BASE}/api/checkout/async`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Idempotency-Key': `live-single-${Date.now()}-${randId}`,
          'X-Correlation-Id': `aula-single-${randId}`
        },
        body: JSON.stringify({
          productId,
          customerName: name,
          customerEmail: email,
          paymentMethod: method
        })
      });
      await pollLiveFlow();
    }

    async function fireFlashSaleBurst(totalBuyers, initialStock, includePaymentRejections) {
      const productId = document.getElementById('productSelect').value;
      const selectEl = document.getElementById('productSelect');
      const productName = selectEl.options[selectEl.selectedIndex].text.split('(')[0].replace('Café:', '').trim();

      showBanner(
        `⚡ Preparando estoque = ${initialStock} un. e disparando ${totalBuyers} compradores SIMULTÂNEOS para '${productName}'...`,
        'indigo'
      );

      await fetch(`${API_BASE}/api/diagnostics/reset-product`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ productId, initialStock, name: productName })
      });

      const methods = ['Card', 'Pix', 'Boleto'];
      const batchId = Date.now();

      const requests = Array.from({ length: totalBuyers }, (_, idx) => {
        const num = idx + 1;
        const isRejectedCard = includePaymentRejections && (num === 2 || num === 4 || num === 6);
        const method = methods[idx % methods.length];
        const customerName = isRejectedCard
          ? `Comprador #${num} (Cartão s/ Limite)`
          : `Saul Santos #${num}`;
        const customerEmail = isRejectedCard
          ? `recusa.comprador${num}@example.com.br`
          : `saulmarinho+${num}@example.com.br`;

        return fetch(`${API_BASE}/api/checkout/async`, {
          method: 'POST',
          headers: {
            'Content-Type': 'application/json',
            'Idempotency-Key': `burst-${batchId}-${num}`,
            'X-Correlation-Id': `burst-${batchId}-req-${num}`
          },
          body: JSON.stringify({
            productId,
            customerName,
            customerEmail,
            paymentMethod: method
          })
        });
      });

      await Promise.all(requests);
      showBanner(
        `✅ Rajada de ${totalBuyers} requisições simultâneas recebida (202 Accepted)! Observe as filas e o estoque convergindo abaixo.`,
        'indigo'
      );
      await pollLiveFlow();
    }

    async function fireIdempotencyBurst() {
      const productId = document.getElementById('productSelect').value;
      const sharedKey = `duplo-clique-${Date.now()}`;

      showBanner(`🔁 Disparando 5 requisições SIMULTÂNEAS com a MESMA chave Idempotency-Key: '${sharedKey}'...`, 'cyan');

      const requests = Array.from({ length: 5 }, (_, idx) =>
        fetch(`${API_BASE}/api/checkout/async`, {
          method: 'POST',
          headers: {
            'Content-Type': 'application/json',
            'Idempotency-Key': sharedKey,
            'X-Correlation-Id': `idem-click-${idx + 1}`
          },
          body: JSON.stringify({
            productId,
            customerName: 'Saul Santos (Clique Duplo 5x)',
            customerEmail: 'saulmarinho+idempotente@example.com.br',
            paymentMethod: 'Pix'
          })
        })
      );

      const responses = await Promise.all(requests);
      const replays = responses.filter(r => r.headers.get('X-Idempotent-Replay') === 'true').length;
      const bodies = await Promise.all(responses.map(r => r.json()));
      const uniqueOrderIds = [...new Set(bodies.map(b => b.orderId))];

      showBanner(
        `🛡️ Idempotência RN07 comprovada: das 5 chamadas simultâneas, apenas ${uniqueOrderIds.length} pedido foi criado (${uniqueOrderIds[0].slice(0, 8)}...) e ${replays} foram bloqueadas como Replay Idempotente!`,
        'cyan'
      );
      await pollLiveFlow();
    }

    async function pollLiveFlow() {
      try {
        const res = await fetch(`${API_BASE}/api/diagnostics/live-flow`);
        if (!res.ok) return;
        const data = await res.json();
        renderDashboard(data);
      } catch {
        // Ignorar falha pontual de polling
      }
    }

    function renderDashboard(data) {
      const p = data.pipeline;
      document.getElementById('metricHttpAttempts').textContent = p.httpCheckoutAttempts;
      document.getElementById('metricOutboxPending').textContent = p.outboxPending;
      document.getElementById('metricOutboxPublished').textContent = p.outboxPublished;
      document.getElementById('metricInFlight').textContent = p.inFlightGatewayPayments;

      // Destacar estágios ativos com animação
      document.getElementById('stageOutbox').classList.toggle('active-stage', p.outboxPending > 0);
      document.getElementById('stageGateway').classList.toggle('active-stage', p.inFlightGatewayPayments > 0);

      // Partições RabbitMQ p0..p3
      const partHtml = data.partitions.map(pt => {
        const active = pt.queuedCreated > 0 || pt.activeReserved > 0;
        return `
          <div class="p-2 rounded border ${active ? 'bg-indigo-950/90 border-indigo-400 text-white active-stage' : 'bg-slate-950 border-slate-800 text-slate-400'}">
            <div class="font-bold text-indigo-300">p${pt.partitionIndex}</div>
            <div class="text-[10px] mt-0.5">Fila: <span class="text-amber-300 font-bold">${pt.queuedCreated}</span></div>
            <div class="text-[10px]">Ativ: <span class="text-sky-300 font-bold">${pt.activeReserved}</span></div>
          </div>
        `;
      }).join('');
      document.getElementById('partitionsGrid').innerHTML = partHtml;

      // Totais globais e Invariante RN01
      let sumConfirmed = 0, sumReleased = 0, sumRejected = 0;
      let allInvariantsValid = true;

      data.products.forEach(prod => {
        sumConfirmed += prod.confirmedOrders;
        sumReleased += prod.releasedByCompensation;
        sumRejected += prod.rejectedOutOfStock;
        if (!prod.invariantRN01Valid) allInvariantsValid = false;
      });

      document.getElementById('totalConfirmed').textContent = sumConfirmed;
      document.getElementById('totalReleased').textContent = sumReleased;
      document.getElementById('totalRejected').textContent = sumRejected;

      const invBadge = document.getElementById('badgeGlobalInvariant');
      if (allInvariantsValid) {
        invBadge.className = "px-1.5 py-0.5 rounded bg-emerald-500/20 text-emerald-300 font-bold";
        invBadge.textContent = "RN01: 100% ÍNTEGRA";
      } else {
        invBadge.className = "px-1.5 py-0.5 rounded bg-rose-500/30 text-rose-300 font-bold";
        invBadge.textContent = "VIOLAÇÃO RN01!";
      }

      // Renderizar Cards dos 3 Cafés
      const prodHtml = data.products.map(prod => {
        const pct = prod.initialStock > 0 ? Math.max(0, Math.min(100, Math.round((prod.currentStock / prod.initialStock) * 100))) : 0;
        const barColor = prod.currentStock === 0 ? 'bg-rose-500' : prod.currentStock <= 2 ? 'bg-amber-500' : 'bg-emerald-500';

        return `
          <div class="bg-slate-900 border border-slate-800 rounded-xl p-4 space-y-3">
            <div class="flex items-start justify-between">
              <div>
                <span class="text-[10px] font-mono uppercase px-2 py-0.5 rounded bg-indigo-500/20 text-indigo-300 border border-indigo-500/30">
                  Partição RabbitMQ: p${prod.partition}
                </span>
                <h3 class="text-base font-bold text-white mt-1.5">${prod.name}</h3>
              </div>
              <div class="text-right font-mono">
                <span class="text-[10px] uppercase text-slate-400 block">Estoque Atual</span>
                <span class="text-2xl font-bold ${prod.currentStock === 0 ? 'text-rose-400' : 'text-emerald-400'}">
                  ${prod.currentStock} <span class="text-xs text-slate-500">/ ${prod.initialStock}</span>
                </span>
              </div>
            </div>

            <!-- Barra de Estoque -->
            <div class="w-full h-2.5 bg-slate-950 rounded-full overflow-hidden border border-slate-800">
              <div class="h-full ${barColor} transition-all duration-300" style="width: ${pct}%"></div>
            </div>

            <!-- Equação Matemática Viva da Invariante RN01 -->
            <div class="bg-slate-950/90 border border-slate-800/90 rounded-lg p-2.5 font-mono text-[11px] flex items-center justify-between">
              <span class="text-slate-400">
                Invariante RN01: <strong class="text-white">${prod.initialStock}</strong> (Inicial) - <strong class="text-emerald-400">${prod.currentStock}</strong> (Atual) =
                <strong class="text-emerald-300">${prod.confirmedOrders}</strong> (Conf.) + <strong class="text-sky-300">${prod.activeReserved}</strong> (Reserv.)
              </span>
              <span class="${prod.invariantRN01Valid ? 'text-emerald-400' : 'text-rose-400'} font-bold">
                ${prod.invariantRN01Valid ? '✓ OK' : '✗ ERRO'}
              </span>
            </div>

            <div class="grid grid-cols-4 gap-2 text-center font-mono text-xs pt-1">
              <div class="bg-slate-950 p-1.5 rounded border border-slate-800/60">
                <span class="block text-[10px] text-amber-300">Na Fila (v1)</span>
                <span class="font-bold text-white">${prod.createdInQueue}</span>
              </div>
              <div class="bg-slate-950 p-1.5 rounded border border-slate-800/60">
                <span class="block text-[10px] text-sky-300">Reservado (v2)</span>
                <span class="font-bold text-white">${prod.activeReserved}</span>
              </div>
              <div class="bg-slate-950 p-1.5 rounded border border-slate-800/60">
                <span class="block text-[10px] text-emerald-400">Confirmado (v4)</span>
                <span class="font-bold text-emerald-400">${prod.confirmedOrders}</span>
              </div>
              <div class="bg-slate-950 p-1.5 rounded border border-slate-800/60">
                <span class="block text-[10px] text-rose-400">Esgot./Comp.</span>
                <span class="font-bold text-rose-400">${prod.rejectedOutOfStock + prod.releasedByCompensation}</span>
              </div>
            </div>
          </div>
        `;
      }).join('');
      document.getElementById('productsContainer').innerHTML = prodHtml;

      // Renderizar Tabela de Pedidos Ao Vivo com Barra de Etapas
      document.getElementById('ordersCountBadge').textContent = `${data.recentOrders.length} pedidos monitorados`;

      if (data.recentOrders.length === 0) {
        document.getElementById('ordersTableBody').innerHTML = `
          <tr>
            <td colspan="6" class="py-8 text-center text-slate-500">
              Nenhum pedido registrado neste lote ainda. Faça um pedido em <strong>localhost:3000</strong> ou clique em um dos botões de disparo acima!
            </td>
          </tr>
        `;
        return;
      }

      const rowsHtml = data.recentOrders.map(ord => {
        const st = ord.status;
        const step1Done = true;
        const step2Done = st !== 'Created';
        const step3Active = st === 'StockReserved' || st === 'PaymentApproved';
        const step3Done = st === 'Confirmed' || st === 'ReservationReleased' || st === 'PaymentFailed';
        const isRejectedOos = st === 'RejectedOutOfStock';

        let badgeClass = 'bg-slate-800 text-slate-300';
        if (st === 'Confirmed') badgeClass = 'bg-emerald-500/20 text-emerald-300 border border-emerald-500/40';
        else if (st === 'StockReserved' || st === 'PaymentApproved') badgeClass = 'bg-sky-500/20 text-sky-300 border border-sky-500/40 active-stage';
        else if (st === 'Created') badgeClass = 'bg-amber-500/20 text-amber-300 border border-amber-500/40 active-stage';
        else if (st === 'ReservationReleased') badgeClass = 'bg-amber-500/20 text-amber-300 border border-amber-500/40';
        else if (st === 'RejectedOutOfStock') badgeClass = 'bg-rose-500/20 text-rose-300 border border-rose-500/40';

        return `
          <tr class="hover:bg-slate-800/40 transition-colors">
            <td class="py-2.5 px-4">
              <div class="font-bold text-white">${ord.customerName}</div>
              <div class="text-[10px] text-slate-400">${ord.orderId.slice(0, 8)}... · ${ord.customerEmail}</div>
            </td>
            <td class="py-2.5 px-3">
              <div class="text-slate-200">${ord.productName}</div>
              <span class="text-[10px] px-1.5 py-0.5 rounded bg-indigo-500/20 text-indigo-300">
                Fila p${ord.partition}
              </span>
            </td>
            <td class="py-2.5 px-3">
              <span class="px-1.5 py-0.5 rounded bg-slate-800 text-slate-200 font-semibold">${ord.paymentMethod}</span>
              <div class="text-[10px] text-slate-500 mt-0.5">${ord.paymentToken}</div>
            </td>
            <td class="py-2.5 px-4">
              <div class="flex items-center gap-1.5 text-[10px]">
                <span class="px-2 py-0.5 rounded font-semibold ${st === 'Created' ? 'bg-amber-400 text-slate-950' : 'bg-emerald-950 text-emerald-400 border border-emerald-700/50'}">
                  1. Outbox (v1)
                </span>
                <span class="text-slate-600">➔</span>
                <span class="px-2 py-0.5 rounded font-semibold ${st === 'Created' ? 'bg-slate-800 text-slate-500' : 'bg-indigo-950 text-indigo-300 border border-indigo-700/50'}">
                  2. Partição p${ord.partition}
                </span>
                <span class="text-slate-600">➔</span>
                ${
                  isRejectedOos
                    ? `<span class="px-2 py-0.5 rounded font-semibold bg-rose-950 text-rose-300 border border-rose-700/50">3. Esgotado na Fila (v2)</span>`
                    : `<span class="px-2 py-0.5 rounded font-semibold ${step3Active ? 'bg-sky-400 text-slate-950 font-bold' : step3Done ? 'bg-emerald-950 text-emerald-400 border border-emerald-700/50' : 'bg-slate-800 text-slate-500'}">
                        3. Reserva+Gateway (v2)
                       </span>
                       <span class="text-slate-600">➔</span>
                       <span class="px-2 py-0.5 rounded font-semibold ${
                         st === 'Confirmed'
                           ? 'bg-emerald-500 text-slate-950 font-bold'
                           : st === 'ReservationReleased'
                             ? 'bg-amber-500 text-slate-950 font-bold'
                             : 'bg-slate-800 text-slate-500'
                       }">
                         4. ${st === 'ReservationReleased' ? 'Compensado +1 (v4)' : 'Confirmed (v4)'}
                       </span>`
                }
              </div>
            </td>
            <td class="py-2.5 px-3">
              <span class="px-2 py-0.5 rounded text-[11px] font-bold ${badgeClass}">
                ${st} (v${ord.version})
              </span>
            </td>
            <td class="py-2.5 px-4 text-[11px] text-slate-300 max-w-xs truncate">
              ${
                st === 'Confirmed'
                  ? `<span class="text-emerald-400">✓ Pago (${ord.gatewayChargeId || 'OK'})</span>`
                  : st === 'ReservationReleased'
                    ? `<span class="text-amber-300">↺ RN06: +1 devolvido ao estoque (${ord.failureReason || 'Recusado'})</span>`
                    : st === 'RejectedOutOfStock'
                      ? `<span class="text-rose-400">✗ RN01: Bloqueado (Estoque = 0)</span>`
                      : `<span class="text-sky-300">⏳ Em processamento assíncrono...</span>`
              }
            </td>
          </tr>
        `;
      }).join('');

      document.getElementById('ordersTableBody').innerHTML = rowsHtml;
    }

    initVisualizer();
  </script>
</body>
</html>
""";
}
