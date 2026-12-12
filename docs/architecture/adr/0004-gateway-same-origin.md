# ADR-0004: nginx gateway serves the SPA and proxies /api (same origin)

- Status: Accepted (routine, reversible; within D1's design)
- Context: The browser talks to two APIs, the refresh cookie must be first-party, and CORS was misconfigured (X-14).

## Decision
An nginx container serves the built frontend and proxies the API route prefixes to creator-service and comment-service. The Vite dev server mirrors the same routes with its proxy. CORS stays disabled by default; an explicit origin allow-list can be set via config.

## Consequences
- (+) No CORS in the normal path. SameSite=Strict cookies work. Security headers (CSP etc.) are set in one place.
- (−) One more container. It is not a full API gateway: it does no auth and no rate limiting (those live in the services).
