-- V010 (owner: creator-service): columns required by TARGET_SPEC §2 / audit BE-S-20..21. Forward-only, additive.

-- Concurrent-refresh grace (§2): a token rotated < 10 s ago may be presented once more and must receive the SAME
-- successor. Only the successor's hash is stored, so the raw successor is kept here as time-limited ASP.NET Data
-- Protection ciphertext for the grace window. It is cleared when the grace is used, when the successor rotates,
-- and on revocation. Never plaintext.
ALTER TABLE auth.refresh_tokens
    ADD COLUMN successor_token_protected text NULL;

-- Instagram token refresh back-off (BE-S-20) and multi-replica claim/lease (BE-S-21): transient failures (429/5xx/
-- network) schedule the next attempt instead of invalidating the token.
ALTER TABLE creators.instagram_tokens
    ADD COLUMN next_refresh_attempt_at timestamptz NULL;
