# ADR-0001: CreatorService is the identity and token authority

- Status: **Accepted** (user decision D1, 2026-12-12)
- Context: No service authenticated callers. Tenancy came from client-supplied `creatorId` (audit X-05).

## Decision
CreatorService owns credentials and issues tokens:
- passwords hashed with ASP.NET Identity `PasswordHasher` (PBKDF2);
- 15-minute RS256 JWT access tokens, published through JWKS and OIDC discovery;
- rotating refresh tokens held in an httpOnly, SameSite=Strict cookie, stored hashed, with family revocation when a rotated token is reused.

Every other service validates JWTs locally against the JWKS. The tenant is taken from `sub` only. Details: `docs/engineering/TARGET_SPEC.md` §2.

## Alternatives
- **Keycloak (OIDC):** mature (MFA, reset flows), less code to own. Rejected for now: heavy container, complex demo setup, and the realm config itself needs hardening.
- **Dedicated AuthService:** cleaner separation, but one more deployable for marginal benefit at this scale.

## Consequences
- (+) No new infrastructure. Standard JwtBearer validation in every .NET service. Asymmetric keys mean no shared secret.
- (−) We own the security-sensitive code, mitigated by established libraries, the rules in the spec and dedicated tests (Flow D, Flow E).
- (−) No MFA or social login. Migrating to an external IdP later only changes the issuer and JWKS URL.
