import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

/**
 * Fatia 3 (Marco 2) — Disputa Extrema sobre Estoque Escasso (Estratégia 2: Checkout Assíncrono + Outbox + Fila Particionada)
 *
 * Cenário idêntico ao Marco 1 para comparação científica direta (OE1):
 * - 2.000 compradores disputando 500 unidades (demanda = 4x o estoque disponível — RNF05).
 * - Valida RNF01 (p95 <= 300ms e p99 <= 800ms), RNF04 (Invariante RN01 100%), RNF07 (Zero perda no Outbox) e RNF08 (Erro < 0,1%).
 */

const BASE_URL = __ENV.STORE_API_URL || 'http://localhost:5001';
const PRODUCT_ID = __ENV.PRODUCT_ID || '77777777-7777-7777-7777-777777777777';
const INITIAL_STOCK = parseInt(__ENV.INITIAL_STOCK || '500', 10);
const TOTAL_BUYERS = parseInt(__ENV.TOTAL_BUYERS || '2000', 10);
const VUS = parseInt(__ENV.VUS || '200', 10);

const acceptedDuration = new Trend('checkout_accepted_duration_ms', true);
const outOfStockDuration = new Trend('checkout_out_of_stock_duration_ms', true);
const acceptedCounter = new Counter('checkout_accepted_202_total');
const fastOutOfStockCounter = new Counter('checkout_fast_out_of_stock_422_total');
const serverErrorRate = new Rate('checkout_server_error_rate');
const invariantCheckRate = new Rate('invariant_rn01_preserved');

export const options = {
  scenarios: {
    flash_sale_particionada_async: {
      executor: 'shared-iterations',
      vus: VUS,
      iterations: TOTAL_BUYERS,
      maxDuration: '120s',
    },
  },
  thresholds: {
    http_req_duration: ['p(95)<300', 'p(99)<800'], // RNF01: p95 <= 300ms e p99 <= 800ms
    checkout_server_error_rate: ['rate<0.001'],    // RNF08: Taxa de erro 5xx < 0,1%
    invariant_rn01_preserved: ['rate==1.0'],       // RNF04: Invariante preservada em 100% das execuções
  },
};

export function setup() {
  const payload = JSON.stringify({
    productId: PRODUCT_ID,
    initialStock: INITIAL_STOCK,
    name: 'Microlote Geisha Reserva — Marco 2 Assíncrono (500 unidades)',
    price: 68.00,
  });

  const res = http.post(`${BASE_URL}/api/diagnostics/reset-product`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  check(res, {
    'Setup preparou estoque inicial de 500 unidades com sucesso': (r) => r.status === 200,
  });

  return { productId: PRODUCT_ID, initialStock: INITIAL_STOCK };
}

export default function (data) {
  const buyerIndex = __ITER + 1;
  const correlationId = `k6-m2-vu${__VU}-it${__ITER}`;
  const idempotencyKey = `idem-m2-vu${__VU}-it${__ITER}`;

  const payload = JSON.stringify({
    productId: data.productId,
    customerName: `Saul Santos #${buyerIndex}`,
    customerEmail: `saulmarinho+${buyerIndex}@example.com.br`,
  });

  const res = http.post(`${BASE_URL}/api/checkout/async`, payload, {
    headers: {
      'Content-Type': 'application/json',
      'X-Correlation-Id': correlationId,
      'Idempotency-Key': idempotencyKey,
      'X-Checkout-Mode': 'async',
    },
  });

  serverErrorRate.add(res.status >= 500);

  if (res.status === 202) {
    acceptedCounter.add(1);
    acceptedDuration.add(res.timings.duration);
  } else if (res.status === 422) {
    fastOutOfStockCounter.add(1);
    outOfStockDuration.add(res.timings.duration);
  }

  check(res, {
    'Status esperado (202 Accepted ou 422 OutOfStock)': (r) => r.status === 202 || r.status === 422,
    'X-Correlation-Id propagado no checkout assíncrono': (r) => r.headers['X-Correlation-Id'] === correlationId,
  });
}

export function teardown(data) {
  let body = null;

  // Aguardar esvaziamento do Transactional Outbox, da fila particionada no RabbitMQ e dos pagamentos em voo
  for (let attempt = 0; attempt < 120; attempt++) {
    const auditRes = http.get(
      `${BASE_URL}/api/diagnostics/invariant/${data.productId}?initialStock=${data.initialStock}`,
      { headers: { 'Accept': 'application/json' } }
    );

    if (auditRes.status === 200) {
      body = auditRes.json();
      if (
        body.unprocessedOutboxMessages === 0 &&
        body.createdPendingOrders === 0 &&
        body.activeStockReservedOrders === 0 &&
        body.inFlightPayments === 0 &&
        body.confirmedOrders === data.initialStock
      ) {
        break;
      }
    }
    sleep(0.25);
  }

  const invariantOk =
    body !== null &&
    body.invariantRN01Valid === true &&
    body.stockNeverNegative === true &&
    body.oversoldUnits === 0 &&
    body.confirmedOrders === data.initialStock &&
    body.currentStock === 0 &&
    body.unprocessedOutboxMessages === 0;

  invariantCheckRate.add(invariantOk);

  check(body, {
    '[RN01 / RNF04] Invariante de estoque válida no PostgreSQL': (b) => b && b.invariantRN01Valid === true,
    '[RN01] Estoque final nunca negativo (currentStock === 0)': (b) => b && b.currentStock === 0,
    '[RN01] Zero unidades vendidas além do estoque (oversoldUnits === 0)': (b) => b && b.oversoldUnits === 0,
    '[RNF05] Totalidade das 500 unidades vendidas (confirmedOrders === 500)': (b) =>
      b && b.confirmedOrders === data.initialStock,
    '[RNF07] Zero mensagens pendentes no Transactional Outbox': (b) =>
      b && b.unprocessedOutboxMessages === 0,
  });

  console.log('=== AUDITORIA AUTOMATIZADA DE INVARIANTE (MARCO 2 — ASSÍNCRONO PARTICIONADO) ===');
  console.log(JSON.stringify(body, null, 2));
}
