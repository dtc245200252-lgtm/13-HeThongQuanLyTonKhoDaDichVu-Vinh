import http from 'k6/http';
import { check } from 'k6';
import { Counter } from 'k6/metrics';

const confirmed = new Counter('orders_confirmed');
const rejected = new Counter('orders_rejected_422');
const errors5xx = new Counter('orders_errors_5xx');

export const options = {
  vus: 150,
  iterations: 150,
  maxDuration: '60s',
};

const BASE_URL = __ENV.BASE_URL || 'http://order-service:8080';
const PRODUCT_ID = Number(__ENV.PRODUCT_ID || 17);

export default function () {
  const payload = JSON.stringify({
    customer_id: `K6-VU-${__VU}`,
    items: [{ product_id: PRODUCT_ID, quantity: 1 }],
  });

  const res = http.post(`${BASE_URL}/orders`, payload, {
    headers: {
      'Content-Type': 'application/json',
      'X-Trace-Id': `k6-load-vu-${__VU}`,
    },
  });

  if (res.status === 201) {
    confirmed.add(1);
  } else if (res.status === 422) {
    rejected.add(1);
  } else if (res.status >= 500) {
    errors5xx.add(1);
  }

  check(res, {
    'status is 201 or 422 (no 5xx)': (r) => r.status === 201 || r.status === 422,
  });
}

