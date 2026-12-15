import http from 'k6/http';
import { check, sleep } from 'k6';

const BASE_URL = __ENV.API_URL || 'https://smartlab-production-ea45.up.railway.app';
const IDENTIFIER = __ENV.TEST_USER || 'baogv@gmail.com';
const PASSWORD = __ENV.TEST_PASS || 'Test@12345';

export const options = {
  stages: [
    { duration: '5s', target: 10 },  // Khởi động: 10 người dùng đồng thời
    { duration: '10s', target: 30 }, // Tải trung bình: 30 người dùng đồng thời
    { duration: '10s', target: 60 }, // Đỉnh tải: 60 người dùng đồng thời
    { duration: '5s', target: 0 },   // Hạ tải
  ],
  thresholds: {
    http_req_failed: ['rate<0.01'],   // Tỷ lệ lỗi < 1%
    http_req_duration: ['p(95)<2000'], // 95% request phản hồi dưới 2 giây
  },
};

export function setup() {
  const res = http.post(
    `${BASE_URL}/api/auth/login`,
    JSON.stringify({ identifier: IDENTIFIER, password: PASSWORD }),
    { headers: { 'Content-Type': 'application/json' } }
  );
  check(res, { 'login 200': (r) => r.status === 200 });
  const body = res.json();
  const token = body?.data?.accessToken || body?.accessToken;
  if (!token) {
    throw new Error(`Không lấy được JWT token (HTTP ${res.status})`);
  }
  return { token };
}

export default function (data) {
  const headers = { Authorization: `Bearer ${data.token}` };

  // 1. Tra cứu danh mục linh kiện & tồn khả dụng
  const r1 = http.get(`${BASE_URL}/api/components?page=1&size=20`, { headers });
  check(r1, { 'components 200': (r) => r.status === 200 });

  // 2. Xem danh sách đơn mượn của các lớp đang phụ trách
  const r2 = http.get(`${BASE_URL}/api/borrow-requests/teaching?page=1&size=20`, { headers });
  check(r2, { 'borrow-requests/teaching 200': (r) => r.status === 200 });

  // 3. Xem danh sách đề tài
  const r3 = http.get(`${BASE_URL}/api/projects?page=1&size=20`, { headers });
  check(r3, { 'projects 200': (r) => r.status === 200 });

  sleep(0.3);
}
