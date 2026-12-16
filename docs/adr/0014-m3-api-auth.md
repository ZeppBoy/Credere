# ADR-0014: M3 API, authentication and OpenAPI-to-TypeScript contract

**Status:** Accepted 2026-12-16 for [M3 decisions D1, D3 and D6](https://github.com/ZeppBoy/Credere/issues/122#issuecomment-7777196545) (approved as recommended). The issuer, audience, permission names, the host-owned identity store and the new dependencies below are proposals that the owner approves on the pull request that adds this ADR; until then they are Planned. Implementation is Planned (M3-C4, M3-05, M3-06, M3-07). The wire contract is [`docs/api.md`](../api.md).

## Context

M3 puts a banker workbench in front of the M2 facades. The browser needs a login, `Credere.Api` needs to validate a bearer token, and the TypeScript client needs types that cannot drift from the API. Three questions were open:

- **D1.** Which local OIDC provider, and which permissions? The docs said "IdentityServer", but [open question #3](../open-questions.md#3-identity-provider-in-dev--local-identityserver-keycloak-or-a-hand-rolled-jwt-issuer) recommended OpenIddict, and Duende IdentityServer carries a commercial licence in production.
- **D3.** How do TypeScript types follow the OpenAPI contract? The frontend doc deferred generation to M4, but M3 builds every screen on the wire types.
- **D6.** How does the UI reach data and actions the facades do not expose? The dashboard needs upcoming disbursements and a loan timeline, and the borrower and treasury steps must not look like underwriting approval.

## Decision

### D1 — OpenIddict as the local OIDC provider, NextAuth in the browser tier, JWT bearer in the API

1. **Provider.** [OpenIddict](https://documentation.openiddict.com/) runs inside `Credere.Api` as a development-only authorization server (`Authentication:LocalIssuer:Enabled`, default `false`; `true` only in `appsettings.Development.json`). It is host composition, not a module, and registers through `AddCredereAuthentication` (M3-C4 creates the empty method; M3-05 fills it). A deployment with a real identity provider turns the local issuer off and sets `Authentication:Authority`; nothing else changes, because the API validates tokens through standard OIDC discovery in both cases.
2. **Flow.** Authorization code with PKCE, a confidential client `credere-banker` held by NextAuth on the server. The password and implicit flows are not enabled.
3. **Issuer and audience (proposed).** Issuer is the API's base URL (`http://localhost:5000/` locally). Audience is `credere-api`. Access tokens are signed JWTs with a 15-minute lifetime; refresh tokens rotate and expire after 8 hours. Signing and encryption keys are generated for development and never committed.
4. **Permissions are scopes (proposed).** The access token's `scope` claim carries the permissions in [`docs/api.md`](../api.md#authorization): `credere.applications.read`, `.submit`, `.decide`, `.accept`; `credere.loans.read`, `.disburse`, `.activate`, `.payments`, `.payoff`; `credere.documents.read`. The API turns each into an authorization policy. A missing or malformed token is 401; a valid token without the scope is 403.
5. **Local provisioning (proposed).** A development-only seeder registers the client, its redirect URIs, the scopes and two demo users, `banker` (every permission) and `viewer` (the three `.read` permissions). Passwords and the client secret come from `dotnet user-secrets` or environment variables, never from source, and are never logged (AGENTS.md §10). The issuer serves a minimal sign-in page for the demo users.
6. **Identity store (proposed).** OpenIddict needs durable application, authorization and token stores. They live in a host-owned `identity` schema of the existing SQL Server, behind an `IdentityDbContext` in `Credere.Api`, with its own generated migrations. It is not a module: it holds no business data, no module references it, and the architecture rules about module `DbContext`s are unchanged. If the owner prefers no host-owned schema, the fallback is an ephemeral store that loses sessions on restart, which needs one more package (an EF Core in-memory provider).
7. **Tokens stay on the server.** NextAuth keeps the access and refresh tokens in its encrypted, `HttpOnly`, `SameSite=Lax` session cookie and refreshes them in its `jwt` callback. The `session` callback exposes no token to client code. Server components read the token with the server-side session helper. Client components call same-origin `/api/proxy/*` route handlers, which attach `Authorization: Bearer` and forward only allow-listed paths. The browser never calls `Credere.Api` directly, so the API enables no CORS.

### D3 — `openapi-typescript`, generated from the committed OpenAPI description

1. `Credere.Api` keeps ASP.NET Core's built-in OpenAPI generation (`AddOpenApi`, already wired) as the source of truth. The generated description is committed as `docs/openapi/credere-api.json`, and `openapi-typescript` turns it into `web/lib/generated/api.d.ts`.
2. One command regenerates both files, and a check mode fails when either differs from what the code produces. M3-C4 names and builds the command. M3-06 and M3-07 regenerate the files with their endpoints. The CI that would run the check does not exist until M7, so until then the check is part of the AGENTS.md §11 local checks for any change to an endpoint or a wire type.
3. Hand-written API types are not allowed in `web/`. The timing in `docs/frontend.md` moves from M4 to M3.
4. **New dependencies, for owner approval (AGENTS.md §4).** M3-C4 pins exact versions in `Directory.Packages.props` and `web/package.json`; no package is installed before this ADR is approved.

   | Package | Where | Purpose |
   |---|---|---|
   | `OpenIddict.AspNetCore`, `OpenIddict.EntityFrameworkCore` | `Credere.Api` | Local authorization server and its EF Core stores |
   | `Microsoft.AspNetCore.Authentication.JwtBearer` | `Credere.Api` | Bearer validation |
   | `next-auth` (Auth.js) | `web/` | OIDC login and server-side session |
   | `openapi-typescript` | `web/` (dev) | Types from the OpenAPI description |

   M3-C4 may add the test and OpenAPI-generation packages it needs (for example `Microsoft.AspNetCore.Mvc.Testing`) and lists them on its PR for approval.

### D6 — Dashboard, timeline and the borrower and treasury steps

1. **Dashboard.** It is built from existing list queries plus one bounded query on each side: Origination `ListAsync` filtered to `Approved` (waiting for acceptance), Servicing `ListDisbursementIntentsAsync` filtered to `Pending` (upcoming disbursements, new), and Servicing `ListAsync` filtered to `PastDue` and `InGrace`. Portfolio projections and aggregates stay in M4 (Reporting).
2. **New public queries (proposed).** `ListDisbursementIntentsAsync` and `GetLoanTimelineAsync` on `IServicingModule`, and a `Limit` and `Offset` on both list filters, as specified in [`docs/api.md`](../api.md#facade-additions-required). They are public API signatures, so the owner approves them on this PR (AGENTS.md §13); M3-C3 or M3-06 implements them (see the plan gap in the PR).
3. **Separate steps.** Underwriting approval, borrower acceptance and treasury confirmation are three endpoints with three permissions (`.decide`, `.accept`, `.disburse`), and the UI shows them as three steps. The demo `banker` holds all three, so one operator can drive the whole journey while the permission model stays visible. The `viewer` user exists to prove 403s.
4. **Who performs what.** Application submission has an endpoint (`.submit`) but no screen in M3; demo applications are created through that endpoint. Borrower acceptance is recorded by the operator on the borrower's behalf, because Credere has no borrower login in M3. Activation precedes the first payment ([loan lifecycle](../domain/loan-lifecycle.md)).

## Consequences

- The frontend, the API and the OpenAPI description share one contract file ([`docs/api.md`](../api.md)). The generated types turn a wire-shape change into a compile error in `web/`.
- Money and rates travel as decimal strings, so JavaScript never rounds them. The cost is a custom JSON converter in the API transport layer and a string-to-number step wherever the UI computes.
- The API host gains authentication, an identity schema and one embedded development issuer. Production would swap the issuer by configuration but has no hardened identity setup in this project's scope.
- Browser traffic goes through a proxy, which costs a hop and a second place to enforce method, path and origin rules, but keeps tokens out of the browser and removes CORS.
- Two new public queries and two filter fields widen the facades. Reporting-style aggregates remain absent until M4.
- The "IdentityServer" wording in the roadmap and frontend doc is replaced. [`docs/status.md`](../status.md) still says "NextAuth + IdentityServer"; the coordinator updates it after the merge.
