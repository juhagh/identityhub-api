# IdentityHub

[![CI](https://github.com/juhagh/identityhub-api/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/juhagh/identityhub-api/actions/workflows/ci.yml)
[![CodeQL](https://github.com/juhagh/identityhub-api/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/juhagh/identityhub-api/actions/workflows/codeql.yml)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)](https://dotnet.microsoft.com)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-18-336791?logo=postgresql&logoColor=white)](https://www.postgresql.org)
[![JWT](https://img.shields.io/badge/Auth-JWT-000000?logo=jsonwebtokens&logoColor=white)](https://jwt.io)
[![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)](https://www.docker.com)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

A .NET 10 authentication API covering registration, JWT access tokens and renewable refresh-token sessions. The main focus is the refresh-token lifecycle: rotation on every refresh, reuse detection, hashed storage, concurrency-safe rotation, a sliding window with an absolute session cap, and revocation across multiple logins.

The solution uses a layered architecture (API, Application, Domain, Infrastructure), PostgreSQL via EF Core, Docker Compose for local development, 67 unit and integration tests, and a GitHub Actions build-and-test pipeline.

## Key engineering decisions

- **Refresh-token reuse detection.** Presenting a revoked refresh token revokes every active session for that user, on the assumption that the token has been stolen.
- **Refresh tokens are hashed at rest.** The database stores only a SHA-256 hash of each refresh token, so a leaked table or backup contains nothing that can be presented to `/auth/refresh`.
- **Sliding expiry with an absolute cap.** Each refresh extends the session, but never past 30 days from the original login. `SessionStartedAt` is carried through every rotation to enforce this.
- **Token rules live in the domain.** `RefreshToken` owns issuance, expiry and revocation logic, and the Domain project has no external package dependencies.
- **Injected time.** Use cases and token generation take `TimeProvider`, so expiry scenarios are tested with a fixed clock.
- **Concurrency-safe rotation.** PostgreSQL's `xmin` system column is mapped as an optimistic concurrency token, so if two requests rotate the same refresh token at once, exactly one commits and the other gets a `401`. A session can never fork into two valid tokens.
- **Set-based revocation.** Logout-all and reuse detection revoke every active session in a single `UPDATE` statement, so revocation is all-or-nothing and can't be undone by a concurrent rotation.
- **Vulnerable dependencies fail the build.** NuGet audits every package, including transitive ones, and any known advisory is treated as an error, so a vulnerable package can't be restored locally or in CI. Package versions are managed centrally in one file, with transitive pinning for patched packages that come in indirectly.
- **Pinned, automatically updated dependencies.** GitHub Actions are pinned to full commit SHAs and Docker base images to digests, so a moved tag can't change what runs. Dependabot proposes updates weekly, and CodeQL scans every pull request.

## Quick start

Requires Docker with Compose v2.

```bash
docker compose up --build -d postgres api
```

The API runs at `http://localhost:8080`, with the OpenAPI document at `http://localhost:8080/openapi/v1.json`. Migrations and role seeding run on startup.

## Architecture

```mermaid
flowchart TD
    API[API: Minimal API endpoints] --> Application[Application: use cases and interfaces]
    API --> Infrastructure[Infrastructure: Identity, JWT, EF Core]
    Application --> Domain[Domain: refresh-token rules and role constants]
    Infrastructure --> Application
    Infrastructure --> Domain
    Infrastructure --> PostgreSQL[(PostgreSQL)]
```

| Project | Responsibility |
| --- | --- |
| `IdentityHub.API` | Request/response contracts, endpoint mapping, authentication middleware, error mapping, startup |
| `IdentityHub.Application` | Register, login, refresh, logout and logout-all use cases; service and repository interfaces; result types and options |
| `IdentityHub.Domain` | Refresh-token issuance, expiry and revocation rules; role constants |
| `IdentityHub.Infrastructure` | ASP.NET Core Identity adapter, JWT generation and validation, EF Core repositories, migrations, role seeding |

Use cases depend on `IIdentityService`, `ITokenService` and `IRefreshTokenRepository`, which Infrastructure implements. Endpoints map use-case results to HTTP responses.

## Features

- Registration through ASP.NET Core Identity, with the default `User` role assigned
- Email and password login returning a JWT access token and an opaque refresh token
- Refresh-token rotation, reuse detection and an absolute session limit
- Refresh tokens stored as SHA-256 hashes, never as raw values
- Concurrent refreshes of the same token: exactly one succeeds
- Logout of a single session, or of all sessions for the authenticated user
- `/users/me` returning the current user's ID, email and roles from the token
- Validation problems and Problem Details responses for failures
- OpenAPI document in Development

## How authentication works

### Credentials and roles

ASP.NET Core Identity stores users and password hashes. The password policy requires at least 12 characters, with uppercase, lowercase, a digit, a non-alphanumeric character and at least two unique characters.

The email address is used as both username and email. `User` and `Admin` roles are seeded at startup; registration always assigns `User`. If role assignment fails, the newly created user is deleted.

### Access tokens

Access tokens are signed with HMAC-SHA256 and carry `sub`, `email`, `jti` and `role` claims. Validation checks issuer, audience, signing key and lifetime, accepts only HMAC-SHA256, and uses zero clock skew. Inbound claim mapping is disabled so endpoints read the original claim names.

### Refresh-token rotation

Refresh tokens are 64 cryptographically random bytes, Base64-encoded. Each login starts a new session with its own token record.

On refresh:

1. Hash the submitted token and look it up by that hash.
2. Reject the token if it is unknown, revoked, expired or past the absolute session limit.
3. Load the user's current email and roles and generate a new token pair.
4. Carry `SessionStartedAt` over to the replacement token.
5. Revoke the old token and record the replacement's hash in `ReplacedByTokenHash`.
6. Save both changes in one `SaveChangesAsync` call. The update of the old token is guarded by its `xmin` value, so the save fails if the row changed after it was read.

The replacement's expiry is:

```text
min(now + RefreshTokenLifetimeDays,
    SessionStartedAt + AbsoluteRefreshTokenLifetimeDays)
```

Development defaults: 15-minute access tokens, a 7-day refresh window and a 30-day absolute session limit.

### Refresh-token storage

The client receives the raw refresh token once, in the login or refresh response. The `RefreshTokens` table stores only its SHA-256 hash, Base64-encoded, in `TokenHash`, and `ReplacedByTokenHash` links a rotated token to its replacement by hash. Login, refresh and logout all hash the submitted value before querying, so the raw token never reaches the database.

A plain, unsalted SHA-256 is enough here. Salts and slow hashes exist to protect low-entropy secrets such as passwords from guessing; a refresh token is 512 bits of random data, so guessing is not feasible, and a deterministic hash is what allows a single indexed lookup.

The `HashRefreshTokens` migration renames the columns and hashes existing rows in place with PostgreSQL's built-in `sha256`, so sessions issued before the change keep working after an upgrade.

### Concurrent requests

Rotation reads a token and writes its replacement in two steps, so two requests carrying the same token could both pass the "not revoked" check. Without protection, both would commit, leaving one session with two valid children and reuse detection unable to see it.

The `RefreshTokens` entity maps PostgreSQL's `xmin` system column as a row version through an EF Core shadow property, so the Domain entity is unchanged. EF Core adds `AND xmin = <value read>` to the `UPDATE` of the old token. The first request commits and changes `xmin`; the second matches no row, and its whole save (revocation plus the new token's `INSERT`) is rolled back. The repository translates EF Core's `DbUpdateConcurrencyException` into an Application-level exception, so Application never references EF Core.

| Request that loses the race | Outcome |
| --- | --- |
| Refresh | `401 Tokens.InvalidRefreshToken`. Losing a race is not treated as reuse, so the user's other sessions are left alone. |
| Logout | `204`. Another request already revoked the token, so logout's goal is met. |

Logout-all and reuse detection don't load tokens at all. They run one set-based `UPDATE` that revokes every active token for the user, so there is no per-row version check that can fail. Because the statement changes `xmin` on every row it touches, a rotation that read one of those tokens earlier fails its own check and cannot leave a surviving child token.

`xmin` already exists on every PostgreSQL table, so the `AddRefreshTokenConcurrencyToken` migration is intentionally empty: it only records the concurrency token in the EF Core model.

### Reuse detection

If a revoked refresh token is submitted to `/auth/refresh`, all active refresh tokens for that user are revoked across every session in a single `UPDATE`, and the request returns `401`. This applies to tokens revoked by logout as well as by rotation, so a client should always discard its old refresh token after a successful refresh.

Missing, unknown, expired and revoked refresh tokens all return the same error code (`Tokens.InvalidRefreshToken`), and unknown users and wrong passwords both return `Users.InvalidCredentials`, so responses don't reveal which case occurred.

### Logout

| Endpoint | Behaviour |
| --- | --- |
| `POST /auth/logout` | Revokes the submitted refresh token. Missing, unknown or already revoked tokens are a no-op. Always returns `204`. |
| `POST /auth/logout-all` | Requires a bearer token. Revokes every active refresh token for the `sub` user in a single `UPDATE` statement. Returns `204`. |

Access tokens are not denylisted, so an issued access token stays valid until it expires (15 minutes by default). Logout ends the renewable session.

## API endpoints

JSON uses camel case. Protected endpoints take `Authorization: Bearer <accessToken>`.

| Method | Path | Auth | Request | Responses |
| --- | --- | --- | --- | --- |
| `POST` | `/auth/register` | None | `email`, `password` | `201` with `userId`; `400` validation problem |
| `POST` | `/auth/login` | None | `email`, `password` | `200` token pair; `401` invalid credentials |
| `POST` | `/auth/refresh` | Refresh token in body | `refreshToken` | `200` new token pair; `401` rejected refresh |
| `POST` | `/auth/logout` | Refresh token in body | `refreshToken` | `204` |
| `POST` | `/auth/logout-all` | Bearer | None | `204`; `401` unauthenticated |
| `GET` | `/users/me` | Bearer | None | `200` with `userId`, `email`, `roles`; `401` unauthenticated |
| `GET` | `/openapi/v1.json` | None | None | OpenAPI document (Development only) |

Login and refresh response:

```json
{
  "accessToken": "<JWT>",
  "refreshToken": "<opaque refresh token>",
  "accessTokenExpiresInSeconds": 900,
  "refreshTokenExpiresInSeconds": 604800,
  "tokenType": "Bearer"
}
```

Near the absolute session limit, `refreshTokenExpiresInSeconds` on a refresh will be shorter than the full window. Login and refresh failures include an `errorCodes` array in the Problem Details body.

## Running locally

Run commands from the repository root.

### API and database in Docker

```bash
docker compose up --build -d postgres api
docker compose logs -f api
docker compose down
```

Data persists in the `identityhub-pgdata` volume.

### API on the host, database in Docker

Requires the .NET 10 SDK.

```bash
docker compose up -d postgres
dotnet run --project src/IdentityHub.API --launch-profile http
```

The `http` profile serves the API at `http://localhost:5022`. Example requests are in `src/IdentityHub.API/IdentityHub.API.http`; the environment file `http-client.env.json` points at port `8080`, so change it to `5022` for this option.

### Configuration

| Setting | Development value |
| --- | --- |
| Database | `localhost:5432`, database `identityhub` |
| Test database | `localhost:5433`, database `identityhubtest` |
| Database credentials | `postgres` / `postgres` |
| Connection string key | `ConnectionStrings:Default` |
| JWT issuer / audience | `IdentityHub` / `IdentityHub.Clients` |
| JWT secret key | `Authentication:Jwt:Secret` |

Development settings are in `src/IdentityHub.API/appsettings.Development.json`. Override them with environment variables such as `ConnectionStrings__Default` and `Authentication__Jwt__Secret`. Outside Development, the database and JWT settings must be supplied; startup validation requires a JWT secret of at least 32 characters and checks token lifetimes are in range. The committed secret and credentials are for local development only.

Migrations run on startup. To apply them manually:

```bash
dotnet tool restore
ASPNETCORE_ENVIRONMENT=Development dotnet ef database update \
  --project src/IdentityHub.Infrastructure \
  --startup-project src/IdentityHub.API
```

### Try it

Use port `8080` for Docker or `5022` for the host profile.

```bash
curl -i http://localhost:8080/auth/register \
  -H 'Content-Type: application/json' \
  -d '{"email":"demo@example.com","password":"DemoPassword123!"}'

curl -s http://localhost:8080/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"email":"demo@example.com","password":"DemoPassword123!"}'
```

Then use the returned tokens:

```bash
curl http://localhost:8080/users/me \
  -H 'Authorization: Bearer <accessToken>'

curl http://localhost:8080/auth/refresh \
  -H 'Content-Type: application/json' \
  -d '{"refreshToken":"<refreshToken>"}'

curl -i -X POST http://localhost:8080/auth/logout-all \
  -H 'Authorization: Bearer <accessToken>'
```

## Testing

67 xUnit tests across four projects:

| Project | Tests | Focus |
| --- | ---: | --- |
| `IdentityHub.Domain.Tests` | 7 | Refresh-token issuance guards, state and revocation |
| `IdentityHub.Application.Tests` | 25 | Login, rotation, expiry, absolute session limit, reuse detection, logout and logout-all; hashing before every lookup and store; missing-token handling; lost rotation races and concurrent logout |
| `IdentityHub.Infrastructure.Tests` | 8 | JWT claims, issuer/audience/signature, expiry, refresh-token format, and SHA-256 hashing against a known value |
| `IdentityHub.API.Tests` | 27 | End-to-end HTTP flows: registration, login, refresh, logout, protected endpoints, reuse invalidating a replacement token, logout across two sessions, and a database check that only token hashes are stored. Repository tests against PostgreSQL: two sessions rotating the same token (only one replacement persists) and set-based revocation scoped to one user |

The concurrency test is deterministic: it loads the same token in two separate `DbContext` scopes, rotates it in both, and saves them one after the other, rather than relying on the timing of parallel HTTP requests.

The API tests run against a real PostgreSQL database through `WebApplicationFactory`. They use the dedicated `postgres-test` service on port `5433`, and clear user data on startup, so don't point them at another database.

```bash
docker compose up -d postgres-test
dotnet test IdentityHub.slnx
```

Unit tests only (no database needed):

```bash
dotnet test tests/IdentityHub.Domain.Tests
dotnet test tests/IdentityHub.Application.Tests
dotnet test tests/IdentityHub.Infrastructure.Tests
```

Coverage:

```bash
dotnet test IdentityHub.slnx --collect:"XPlat Code Coverage"
```

## Continuous integration

GitHub Actions (`.github/workflows/ci.yml`) runs two jobs in parallel on every push and pull request to `main`:

| Job | What it checks |
| --- | --- |
| `build-test` | Starts a `postgres:18-alpine` service on port `5433`, then restores, builds in Release and runs the full test suite |
| `docker-smoke-test` | Builds the API image with Docker Compose, starts it with PostgreSQL, and registers a user through `POST /auth/register`, expecting `201 Created`. On failure it prints the container logs |

The smoke test covers what the unit and integration tests can't: the Dockerfile, the base images, startup configuration and migrations against a real database. Base-image updates from Dependabot are therefore verified end to end before merge.

Restore runs a NuGet vulnerability audit over direct and transitive packages. Advisories of any severity (`NU1901`–`NU1904`) are configured as errors in `Directory.Build.props`, so the pipeline fails as soon as a package with a known vulnerability is introduced or a new advisory is published for an existing one.

## Supply-chain security

| Control | What it does |
| --- | --- |
| NuGet audit as errors | Restore fails on any package, direct or transitive, with a known advisory |
| Dependabot | Weekly update PRs for NuGet packages, GitHub Actions and Docker base images (`.github/dependabot.yml`) |
| CodeQL | Static analysis of the C# code with the `security-extended` query suite on every push and pull request to `main`, plus a weekly scheduled scan |
| SHA-pinned actions | Every `uses:` references a full commit SHA, with the release tag in a comment for readability and Dependabot updates |
| Digest-pinned images | The Dockerfile's `sdk` and `aspnet` base images are pinned by digest, so builds are reproducible and base-image changes arrive as reviewed PRs, checked by the Docker smoke test |
| Least-privilege workflows | Each job declares only the token permissions it needs, and checkout doesn't keep the token in the workspace |
| Secret scanning | GitHub secret scanning with push protection blocks commits that contain credentials |

Dependabot groups the ASP.NET Core, EF Core, Microsoft.Extensions and Npgsql packages so they always update together, because these packages set minimum versions for each other and NuGet fails the restore (`NU1605`) if one moves without the others. Major-version updates for the framework packages are ignored, keeping the project on .NET 10 (LTS).

To report a vulnerability, see [SECURITY.md](SECURITY.md).

## Dependency management

- **Central Package Management.** Every package version lives in `Directory.Packages.props`; project files list only the packages they use, so all projects stay on the same version of each package.
- **Transitive pinning.** `CentralPackageTransitivePinningEnabled` lets a central version override an indirect dependency. `Microsoft.Bcl.Cryptography` is pinned this way to a patched release, because the latest `Microsoft.IdentityModel` packages still pull in a vulnerable version.
- **Shared build settings.** Target framework, nullable reference types, implicit usings and the audit rules are defined once in `Directory.Build.props`.
- **Staying on .NET 10 (LTS).** Security updates are taken as patch releases within 10.0.x rather than major-version upgrades.

## Tech stack

| Area | Technology |
| --- | --- |
| Runtime and API | C#, .NET 10, ASP.NET Core Minimal APIs |
| Users and roles | ASP.NET Core Identity with GUID keys |
| Persistence | EF Core 10, Npgsql, PostgreSQL 18 |
| Tokens | JWT bearer authentication, Microsoft.IdentityModel.JsonWebTokens, HMAC-SHA256 |
| API description | ASP.NET Core OpenAPI |
| Tests | xUnit, NSubstitute, WebApplicationFactory, Coverlet |
| Build and CI | Multi-stage Dockerfile, Docker Compose, GitHub Actions, NuGet Central Package Management and vulnerability auditing, Dependabot, CodeQL |

## Project structure

```text
.github/
  workflows/                 # CI build-and-test, CodeQL analysis
  dependabot.yml             # Weekly dependency updates
Directory.Build.props        # Shared build settings and NuGet audit rules
Directory.Packages.props     # Central package versions
SECURITY.md                  # Vulnerability reporting policy
src/
  IdentityHub.API/
    Endpoints/Auth/          # Auth contracts and routes
    Endpoints/Users/         # Current-user endpoint
    Common/Extensions/       # Claim extraction
  IdentityHub.Application/
    Features/                # Register, Login, RefreshTokens, Logout, LogoutAll
    Common/                  # Interfaces, options, results, errors
  IdentityHub.Domain/
    Entities/RefreshToken.cs # Session and token rules
    Constants/UserRoles.cs
  IdentityHub.Infrastructure/
    Identity/                # Identity adapter and JWT services
    Persistence/             # DbContext, repository, mappings, migrations
tests/
  IdentityHub.API.Tests/
  IdentityHub.Application.Tests/
  IdentityHub.Domain.Tests/
  IdentityHub.Infrastructure.Tests/
```

## Roadmap

Planned next:

- A short grace period for near-simultaneous refreshes of the same token (for example, two browser tabs), so the second request gets a usable token pair instead of a `401`
- Account lockout after repeated failed logins, and rate limiting on the auth endpoints
- A cleanup job for expired and revoked tokens

Out of scope for this project: email confirmation, password reset, MFA, external login providers, role administration endpoints and an OAuth/OIDC server.

## License

[MIT](LICENSE) — Copyright © 2026 Juha Anttila.
