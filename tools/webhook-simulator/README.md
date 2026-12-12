# webhook-simulator

Sends a realistic, signed Instagram `comments` webhook to ingestion-service (`POST /api/webhooks/instagram`).
Python 3.9+, standard library only.

```bash
export META_APP_SECRET=...            # same value the ingestion service has (Meta__AppSecret); never printed
python tools/webhook-simulator/webhook_simulator.py --creator-ig-id 17841405309211844
python tools/webhook-simulator/webhook_simulator.py --creator-ig-id 17841405309211844 \
    --text "WIN a FREE iPhone!!! click the link in my bio" --username win_free_iphone_now
python tools/webhook-simulator/webhook_simulator.py --creator-ig-id 17841405309211844 --duplicate          # 200 twice, one outbox row
python tools/webhook-simulator/webhook_simulator.py --creator-ig-id 17841405309211844 --invalid-signature  # expects 401
```

- `--creator-ig-id` must be the Instagram account id of a creator connected via `POST /api/creator/instagram`;
  otherwise ingestion answers 200 but drops the comment (`dropped: 1` in the response).
- Ids not given are random 17-digit strings. `--url` defaults to `http://localhost:5300/api/webhooks/instagram`.
- Exit code: 0 when the HTTP status matches the expectation (200, or 401 with `--invalid-signature`), 1 otherwise,
  2 if `META_APP_SECRET` is missing.
- With creator-service down, ingestion returns 503 (Meta would retry); the tool reports `MISMATCH`.
