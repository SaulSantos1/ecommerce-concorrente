import http from 'k6/http';
import { check } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

/**
 * Fatia 2 (Marco 1) — Disputa Extrema sobre Estoque Escasso (Estratégia Transacional SQL)
 *
 * Cenário canônico da Proposta (Seção 1, Seção 2.2 e Seção 11.2):
 * - 2.000 compradores disputando 500 unidades (demanda = 4x o estoque disponível — RNF05).
 * - Verificação automatizada da invariante binária (RN01 / RNF04) no teardown() consultando o banco via API.
 */

const BASE_URL = __ENV.STORE_API_URL || 'http://localhost:5001';
const PRODUCT_ID = __ENV.PRODUCT_ID || '99999999-9999-9999-9999-999999999999';
const INITIAL_STOCK = parseInt(__ENV.INITIAL_STOCK || '500', 10);
const TOTAL_BUYERS = parseInt(__ENV.TOTAL_BUYERS || '2000', 10);
const VUS = parseInt(__ENV.VUS || '200', 10);

const confirmedDuration = new Trend('checkout_confirmed_duration_ms', true);
const outOfStockDuration = new Trend('checkout_out_of_stock_duration_ms', true);
const confirmedCounter = new Counter('checkout_confirmed_total');
const outOfStockCounter = new Counter('checkout_out_of_stock_total');
const serverErrorRate = new Rate('checkout_server_error_rate');
const invariantCheckRate = new Rate('invariant_rn01_preserved');

export const options = {
  scenarios: {
    flash_sale_transacional: {
      executor: 'shared-iterations',
      vus: VUS,
      iterations: TOTAL_BUYERS,
      maxDuration: '120s',
    },
  },
  thresholds: {
    checkout_server_error_rate: ['rate<0.001'], // RNF08: Taxa de erro 5xx < 0,1%
    invariant_rn01_preserved: ['rate==1.0'],    // RNF04: Invariante preservada em 100% das execuções
  },
};

export function setup() {
  const payload = JSON.stringify({
    productId: PRODUCT_ID,
    initialStock: INITIAL_STOCK,
    name: 'Microlote Geisha Reserva — Marco 1 (500 unidades)',
    price: 68.00,
  });

  const res = http.post(`${BASE_URL}/api/diagnostics/reset-product`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  check(res, {
    'Setup preparou estoque inicial com sucesso': (r) => r.status === 200,
  });

  return { productId: PRODUCT_ID, initialStock: INITIAL_STOCK };
}

export default function (data) {
  const buyerIndex = __ITER + 1;
  const correlationId = `k6-m1-vu${__VU}-it${__ITER}`;

  const payload = JSON.stringify({
    productId: data.productId,
    customerName: `Saul Santos #${buyerIndex}`,
    customerEmail: `saulmarinho+${buyerIndex}@example.com.br`,
  });

  const res = http.post(`${BASE_URL}/api/checkout`, payload, {
    headers: {
      'Content-Type': 'application/json',
      'X-Correlation-Id': correlationId,
    },
  });

  serverErrorRate.add(res.status >= 500);

  if (res.status === 200) {
    confirmedCounter.add(1);
    confirmedDuration.add(res.timings.duration);
  } else if (res.status === 422) {
    outOfStockCounter.add(1);
    outOfStockDuration.add(res.timings.duration);
  }

  check(res, {
    'Status esperado (200 Confirmed ou 422 OutOfStock)': (r) => r.status === 200 || r.status === 422,
    'X-Correlation-Id propagado no checkout': (r) => r.headers['X-Correlation-Id'] === correlationId,
  });
}

export function teardown(data) {
  const auditRes = http.get(
    `${BASE_URL}/api/diagnostics/invariant/${data.productId}?initialStock=${data.initialStock}`,
    { headers: { 'Accept': 'application/json' } }
  );

  const body = auditRes.json();

  const invariantOk =
    auditRes.status === 200 &&
    body.invariantRN01Valid === true &&
    body.stockNeverNegative === true &&
    body.oversoldUnits === 0 &&
    body.confirmedOrders === data.initialStock &&
    body.currentStock === 0;

  invariantCheckRate.add(invariantOk);

  check(body, {
    '[RN01 / RNF04] Invariante de estoque válida no PostgreSQL': (b) => b.invariantRN01Valid === true,
    '[RN01] Estoque final nunca negativo (currentStock === 0)': (b) => b.currentStock === 0,
    '[RN01] Zero unidades vendidas além do estoque (oversoldUnits === 0)': (b) => b.oversoldUnits === 0,
    '[RNF05] Totalidade das unidades vendidas (confirmedOrders === initialStock)': (b) =>
      b.confirmedOrders === data.initialStock,
  });

  console.log('=== AUDITORIA AUTOMATIZADA DE INVARIANTE (MARCO 1) ===');
  console.log(JSON.stringify(body, null, 2));
}
