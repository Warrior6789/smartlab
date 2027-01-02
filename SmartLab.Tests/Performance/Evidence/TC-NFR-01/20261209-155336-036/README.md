# TC-NFR-01 performance evidence

The k6 v2.4.0 run started on 9 December 2026 at 15:53:36 (UTC+7) against the Railway deployment used for testing. A one-user preflight verified the configured request mix before the acceptance run. The acceptance profile ramped to 200 virtual users over one minute, held for three minutes and ramped down over 30 seconds.

| Metric | Observed | BM04 v1.4 criterion |
| --- | ---: | ---: |
| Peak concurrent virtual users | 200 | 200 |
| General API p95 | 133.50 ms | < 1,000 ms |
| List API p95 | 91.11 ms | < 2,000 ms |
| Requests | 42,719 | |
| HTTP failures, connection errors and HTTP 5xx | 0 | |

Both latency thresholds passed for the measured run. At the time of the run, the test data contained 165 components, 69 users, 36 borrowing requests, 520 inventory transactions and 20 stock receipts.

The Railway deployment commit was unavailable. Commit `5d40e3b` identifies the local backend checkout and CI RUN-12 reference. The two JSON exports retain the recorded metrics and request groups. The hostname is omitted from their `origin` field.

- [One-user preflight](preflight.json)
- [200-user acceptance run](summary.json)
