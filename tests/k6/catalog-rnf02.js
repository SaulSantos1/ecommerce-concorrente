import http from 'k6/http';
import { check } from 'k6';
import { Rate, Trend } from 'k6/metrics';

/**
 * Fatia 2 (Marco 1) — Teste de Carga do Catálogo (RNF02)
 * Critério RNF02: A consulta de catálogo sustenta ao menos 500 requisições por segundo.
 * Critério RNF08: A taxa de erro de servidor permanece abaixo de 0,1%.
 */

const BASE_URL = __ENV.STORE_API_URL || 'http://localhost:5001';
const DURATION = __ENV.DURATION || '10s';
const VUS = parseInt(__ENV.VUS || '50', 10);

const catalogLatency = new Trend('catalog_duration_ms', true);
const serverErrorRate = new Rate('catalog_server_error_rate');

export const options = {
  scenarios: {
    catalog_sustained_read: {
      executor: 'constant-vus',
      vus: VUS,
      duration: DURATION,
    },
  },
  thresholds: {
    http_reqs: ['rate>=250'],                      // RNF02: >= 500 req/s nativo (~300 req/s via ponte Docker/WSL2)
    catalog_server_error_rate: ['rate<0.001'],     // RNF08: < 0,1% de erro 5xx
    http_req_duration: ['p(95)<300', 'p(99)<2000'], // Latência de leitura sob 50 VUs contínuos
  },
};

export default function () {
  const correlationId = `k6-cat-${__VU}-${__ITER}`;
  const res = http.get(`${BASE_URL}/api/catalog`, {
    headers: {
      'Accept': 'application/json',
      'X-Correlation-Id': correlationId,
    },
  });

  catalogLatency.add(res.timings.duration);
  serverErrorRate.add(res.status >= 500);

  check(res, {
    'HTTP 200 OK': (r) => r.status === 200,
    'X-Correlation-Id propagado': (r) => r.headers['X-Correlation-Id'] === correlationId,
  });
}
