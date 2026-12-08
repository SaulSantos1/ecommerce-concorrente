import http from 'k6/http';
import { check, sleep } from 'k6';
import exec from 'k6/execution';
import { Counter, Rate, Trend } from 'k6/metrics';

/**
 * Fatia 2 (Marco 1) — Validação de Compensação sob Falha de Pagamento (RN06)
 *
 * Verifica que recusas determinísticas no gateway ("recusa+...@example.com.br")
 * transitam o pedido para ReservationReleased, devolvem a unidade ao estoque
 * e preservam a invariante RN01 sob concorrência.
 */

const BASE_URL = __ENV.STORE_API_URL || 'http://localhost:5001';
const PRODUCT_ID = __ENV.PRODUCT_ID || '88888888-8888-8888-8888-888888888888';
const INITIAL_STOCK = parseInt(__ENV.INITIAL_STOCK || '50', 10);

const confirmedCounter = new Counter('rn06_confirmed_total');
const rejectedCounter = new Counter('rn06_payment_rejected_total');
const outOfStockCounter = new Counter('rn06_out_of_stock_total');
const compensationDuration = new Trend('rn06_payment_rejected_duration_ms', true);
const invariantCheckRate = new Rate('rn06_invariant_preserved');

export const options = {
  scenarios: {
    wave1_mixed_failures: {
      executor: 'shared-iterations',
      vus: 50,
      iterations: 150,
      maxDuration: '30s',
    },
    wave2_recovery_buyers: {
      executor: 'shared-iterations',
      vus: 30,
      iterations: 60,
      startTime: '4s',
      maxDuration: '30s',
    },
  },
  thresholds: {
    rn06_invariant_preserved: ['rate==1.0'],
  },
};

export function setup() {
  const payload = JSON.stringify({
    productId: PRODUCT_ID,
    initialStock: INITIAL_STOCK,
    name: 'Microlote Catucaí — Teste k6 Compensação RN06',
    price: 62.00,
  });

  http.post(`${BASE_URL}/api/diagnostics/reset-product`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  return { productId: PRODUCT_ID, initialStock: INITIAL_STOCK };
}

export default function (data) {
  // Na Onda 1, os primeiros 15 VUs na sua primeira iteração simulam recusa determinística de cartão;
  // Na Onda 2 (repescagem), 100% dos compradores são legítimos para adquirir o estoque devolvido pela compensação RN06.
  const isWave1 = exec.scenario.name === 'wave1_mixed_failures';
  const isFailingCard = isWave1 && __VU <= 15 && __ITER === 0;
  const email = isFailingCard
    ? `recusa+${__VU}-${__ITER}@example.com.br`
    : `saulmarinho+${__VU}-${__ITER}@example.com.br`;

  const payload = JSON.stringify({
    productId: data.productId,
    customerName: isFailingCard ? `Saul Santos Recusa #${__ITER}` : `Saul Santos #${__ITER}`,
    customerEmail: email,
  });

  const res = http.post(`${BASE_URL}/api/checkout`, payload, {
    headers: { 'Content-Type': 'application/json' },
  });

  if (res.status === 200) {
    confirmedCounter.add(1);
  } else if (res.status === 422) {
    const body = res.json();
    if (body && body.code === 'PAYMENT_REJECTED') {
      rejectedCounter.add(1);
      compensationDuration.add(res.timings.duration);
    } else {
      outOfStockCounter.add(1);
    }
  }

  check(res, {
    'Status válido (200 ou 422)': (r) => r.status === 200 || r.status === 422,
  });
}

export function teardown(data) {
  sleep(0.5);
  const auditRes = http.get(
    `${BASE_URL}/api/diagnostics/invariant/${data.productId}?initialStock=${data.initialStock}`,
    { headers: { 'Accept': 'application/json' } }
  );

  const body = auditRes.json();
  const ok =
    auditRes.status === 200 &&
    body.invariantRN01Valid === true &&
    body.reservationReleasedOrders > 0 &&
    body.confirmedOrders === data.initialStock &&
    body.currentStock === 0;

  invariantCheckRate.add(ok);

  check(body, {
    '[RN01] Invariante preservada após compensações': (b) => b.invariantRN01Valid === true,
    '[RN06] Reservas recusadas foram liberadas (ReservationReleased > 0)': (b) => b.reservationReleasedOrders > 0,
    '[RNF05] Estoque devolvido foi integralmente vendido na repescagem': (b) => b.confirmedOrders === data.initialStock,
  });

  console.log('=== AUDITORIA DE COMPENSAÇÃO RN06 ===');
  console.log(JSON.stringify(body, null, 2));
}
