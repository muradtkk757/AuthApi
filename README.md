# User Authentication API

**[English](#english)** | **[Azərbaycanca](#azərbaycanca)**

## English

A PostgreSQL-backed authentication REST API built with **.NET 10**, **ASP.NET Core Web API**, **Entity Framework Core 10**, **BCrypt**, and **JWT Bearer authentication** (NV ProjectLab — Backend Task 3).

Supports user registration and login, salted BCrypt password hashing, short-lived JWT access tokens, **refresh token rotation with reuse detection**, rate-limited authentication endpoints, and protected profile routes with standardized RFC 7807 `ProblemDetails` error responses.

## Architecture

```text
+--------------------+    HTTP / JSON (+ Bearer JWT)    +----------------------------------------+    SQL / Npgsql    +------------------+
|  Client            | -------------------------------> |  AuthApi (.NET 10)                     | -----------------> |  PostgreSQL 18   |
|  Scalar / Swagger  |                                  |  GlobalExceptionMiddleware             |                    |  users           |
|  Postman           |                                  |  Rate Limiter -> JWT Auth -> Control.  |                    |  refresh_tokens  |
+--------------------+                                  |  AuthService / TokenService / UserSvc  |                    +------------------+
                                                        +----------------------------------------+
```

## Features

- **Registration & Login** with trimmed, lowercased email normalization and duplicate detection (`409 Conflict`).
- **Password Security** using `BCrypt.Net-Next` (configurable work factor, default `11`); password hashes are never returned in API responses.
- **Uniform Login Errors** (`401 Invalid email or password.`) to prevent user enumeration.
- **JWT Access Tokens** signed with HMAC-SHA256 (`sub`, `email`, `name`, `jti`), verified with strict issuer, audience, signing key, and lifetime checks.
- **Refresh Token Rotation & Reuse Detection**: raw tokens are generated with 64 cryptographic random bytes and stored only as SHA-256 hex hashes. Rotating revokes the old token; reusing a revoked token revokes all remaining active tokens for that user.
- **Protected Routes** (`GET /api/users/me`, `PATCH /api/users/me`, `POST /api/auth/logout`) returning consistent `application/problem+json` `401` responses when unauthenticated.
- **Rate Limiting** on `register`, `login`, and `refresh` endpoints (fixed-window per client IP, returning `429 ProblemDetails`).
- **Interactive API Docs**: OpenAPI v1 (`/openapi/v1.json`), **Scalar UI** (`/scalar/v1`), and **Swagger UI** (`/swagger`).

## Tech Stack

- **.NET 10** (`net10.0`) — ASP.NET Core Web API
- **Entity Framework Core 10** + **Npgsql** (PostgreSQL)
- **JWT Bearer Authentication** (`Microsoft.AspNetCore.Authentication.JwtBearer`)
- **BCrypt.Net-Next** (password hashing)
- **OpenAPI** + **Scalar.AspNetCore** + **Swashbuckle Swagger UI**
- **Docker** & **Docker Compose** (PostgreSQL 18 + API)
- **xUnit** + **Microsoft.AspNetCore.Mvc.Testing** + EF Core InMemory
- **Postman Collection** (`postman/AuthApi.postman_collection.json`)

## Project Structure

```text
task-3-auth-api/
├── AuthApi.sln
├── src/AuthApi/
│   ├── Controllers/
│   │   ├── AuthController.cs
│   │   ├── UsersController.cs
│   │   └── ClaimsPrincipalExtensions.cs
│   ├── Data/
│   │   ├── AppDbContext.cs
│   │   ├── DesignTimeDbContextFactory.cs
│   │   └── Migrations/
│   ├── DTOs/
│   ├── Exceptions/
│   ├── Middleware/
│   │   └── GlobalExceptionMiddleware.cs
│   ├── Models/
│   │   ├── User.cs
│   │   └── RefreshToken.cs
│   ├── Options/
│   │   ├── JwtOptions.cs
│   │   ├── SecurityOptions.cs
│   │   └── RateLimitingOptions.cs
│   ├── Properties/launchSettings.json
│   ├── Services/
│   │   ├── IAuthService.cs / AuthService.cs
│   │   ├── ITokenService.cs / TokenService.cs
│   │   ├── IPasswordHasher.cs / BcryptPasswordHasher.cs
│   │   └── IUserService.cs / UserService.cs
│   ├── Program.cs
│   └── appsettings.json
├── tests/AuthApi.Tests/
│   ├── CustomWebApplicationFactory.cs
│   └── AuthApiTests.cs
├── postman/
│   └── AuthApi.postman_collection.json
├── Dockerfile
├── docker-compose.yml
├── .dockerignore
├── .env.example
├── .gitignore
├── dotnet-tools.json
└── README.md
```

## Quick Start

Both Docker and local execution expose the API at **`http://localhost:5081`**.

### Option A: Run with Docker Compose (Recommended)

Starts PostgreSQL 18, waits for database health, automatically applies EF Core migrations (`AUTO_MIGRATE=true`), and starts the API:

```bash
docker compose up --build
```

Stop and remove containers:

```bash
docker compose down
```

### Option B: Run Locally (.NET 10 SDK + PostgreSQL)

1. If your local PostgreSQL uses a custom port or password, create `src/AuthApi/appsettings.Development.json` (excluded from Git via `.gitignore`) or set `ConnectionStrings__DefaultConnection` (see [`.env.example`](.env.example)):

   ```json
   {
     "ConnectionStrings": {
       "DefaultConnection": "Host=localhost;Port=5432;Database=auth_api;Username=postgres;Password=your-password"
     }
   }
   ```

2. Restore tools and apply migrations to your local PostgreSQL database (`auth_api`):

   ```bash
   dotnet tool restore
   dotnet ef database update --project src/AuthApi --startup-project src/AuthApi
   ```

3. Run the API (automatically opens Scalar UI in the browser at `http://localhost:5081/scalar/v1`):

   ```bash
   dotnet run --project src/AuthApi
   ```

## Interactive Docs & Postman

- **Scalar UI (default launch URL):** `http://localhost:5081/scalar/v1`
- **Swagger UI:** `http://localhost:5081/swagger`
- **OpenAPI JSON:** `http://localhost:5081/openapi/v1.json`
- **Postman Collection:** Import [`postman/AuthApi.postman_collection.json`](postman/AuthApi.postman_collection.json) — test scripts automatically store `accessToken` and `refreshToken` after `Register`, `Login`, and `Refresh`.

## Environment Variables

See [`.env.example`](.env.example) for a complete template.

| Variable | Description | Default |
| :--- | :--- | :--- |
| `ConnectionStrings__DefaultConnection` | PostgreSQL connection string | `Host=localhost;Port=5432;Database=auth_api;...` |
| `Jwt__SecretKey` | Signing secret key (minimum 32 characters) | Dev-only placeholder |
| `Jwt__Issuer` | Expected JWT issuer | `AuthApi` |
| `Jwt__Audience` | Expected JWT audience | `AuthApiClient` |
| `Jwt__AccessTokenMinutes` | Access token lifetime in minutes | `15` |
| `Jwt__RefreshTokenDays` | Refresh token lifetime in days | `7` |
| `Security__BcryptWorkFactor` | BCrypt cost factor (`4`–`14`) | `11` |
| `RateLimiting__Enabled` | Enable rate limiting on auth endpoints | `true` |
| `RateLimiting__AuthPermitLimit` | Requests allowed per window per IP | `10` |
| `RateLimiting__AuthWindowSeconds` | Rate limit window in seconds | `60` |
| `AUTO_MIGRATE` | Apply pending EF migrations on startup | `true` (Docker) |

## API Endpoints

| Method | Endpoint | Auth | Description | Status Codes |
| :--- | :--- | :--- | :--- | :--- |
| `GET` | `/health` | Public | API and PostgreSQL connectivity health check | `200`, `503` |
| `POST` | `/api/auth/register` | Public | Register a new user, hash password with BCrypt, return tokens | `201`, `400`, `409`, `429` |
| `POST` | `/api/auth/login` | Public | Authenticate user credentials, update `lastLoginAtUtc`, return tokens | `200`, `400`, `401`, `429` |
| `POST` | `/api/auth/refresh` | Public | Rotate a valid refresh token and issue a new token pair | `200`, `400`, `401`, `429` |
| `GET` | `/api/auth/sessions` | **Bearer JWT** | List active refresh token sessions for the current user | `200`, `401` |
| `POST` | `/api/auth/logout` | **Bearer JWT** | Revoke the submitted refresh token for the current user | `204`, `400`, `401` |
| `POST` | `/api/auth/logout-all` | **Bearer JWT** | Revoke all active refresh token sessions for the current user | `200`, `401` |
| `GET` | `/api/users` | **Bearer JWT** | Paginated directory of registered users (`?search=&page=&pageSize=`) | `200`, `400`, `401` |
| `GET` | `/api/users/{id}` | **Bearer JWT** | Retrieve a registered user's public profile by ID | `200`, `401`, `404` |
| `GET` | `/api/users/me` | **Bearer JWT** | Retrieve the currently authenticated user's profile | `200`, `401`, `404` |
| `PATCH` | `/api/users/me` | **Bearer JWT** | Update the currently authenticated user's `fullName` | `200`, `400`, `401`, `404` |
| `PUT` | `/api/users/me/password` | **Bearer JWT** | Change password and revoke all active refresh token sessions | `204`, `400`, `401`, `404` |
| `DELETE` | `/api/users/me` | **Bearer JWT** | Permanently delete the current account after password verification | `204`, `400`, `401`, `404` |

## Request & Response Examples

### Register — `POST /api/auth/register`

Request:
```json
{
  "fullName": "Ada Lovelace",
  "email": "ada@example.com",
  "password": "StrongPassword123!"
}
```

Response (`201 Created`):
```json
{
  "accessToken": "eyJhbGciOiJIUzI1NiIs...",
  "tokenType": "Bearer",
  "accessTokenExpiresAtUtc": "2026-12-19T13:15:00Z",
  "refreshToken": "f9Kp2q...",
  "refreshTokenExpiresAtUtc": "2026-12-26T13:00:00Z",
  "user": {
    "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
    "fullName": "Ada Lovelace",
    "email": "ada@example.com",
    "createdAtUtc": "2026-12-19T13:00:00Z",
    "updatedAtUtc": "2026-12-19T13:00:00Z"
  }
}
```

### Login — `POST /api/auth/login`

Request:
```json
{
  "email": "ada@example.com",
  "password": "StrongPassword123!"
}
```

Response (`200 OK`): same `AuthResponse` structure as Register.

### Get Current User — `GET /api/users/me`

Header:
```text
Authorization: Bearer <accessToken>
```

Response (`200 OK`):
```json
{
  "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "fullName": "Ada Lovelace",
  "email": "ada@example.com",
  "createdAtUtc": "2026-12-19T13:00:00Z",
  "updatedAtUtc": "2026-12-19T13:00:00Z",
  "lastLoginAtUtc": "2026-12-19T13:00:00Z"
}
```

### List Registered Users — `GET /api/users?search=&page=1&pageSize=20`

Header: `Authorization: Bearer <accessToken>`

Response (`200 OK`):
```json
{
  "items": [
    {
      "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "fullName": "Ada Lovelace",
      "email": "ada@example.com",
      "createdAtUtc": "2026-12-19T13:00:00Z",
      "updatedAtUtc": "2026-12-19T13:00:00Z",
      "lastLoginAtUtc": "2026-12-19T13:00:00Z"
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1,
  "totalPages": 1
}
```

### Get User By ID — `GET /api/users/{id}`

Header: `Authorization: Bearer <accessToken>` — returns `UserProfileResponse` (`200 OK`) or `404 Not Found`.

### Update Current User — `PATCH /api/users/me`

Header:
```text
Authorization: Bearer <accessToken>
```

Request:
```json
{
  "fullName": "Ada King-Lovelace"
}
```

Response (`200 OK`): updated `UserProfileResponse`.

### Change Password — `PUT /api/users/me/password`

Header: `Authorization: Bearer <accessToken>`

Request:
```json
{
  "currentPassword": "StrongPassword123!",
  "newPassword": "NewStrongPassword456!"
}
```

Response: `204 No Content` (revokes all active refresh token sessions).

### Delete Account — `DELETE /api/users/me`

Header: `Authorization: Bearer <accessToken>`

Request:
```json
{
  "password": "NewStrongPassword456!"
}
```

Response: `204 No Content`.

### Refresh Token — `POST /api/auth/refresh`

Request:
```json
{
  "refreshToken": "<refreshToken>"
}
```

Response (`200 OK`): new `AuthResponse` with rotated `refreshToken`.

### Active Sessions — `GET /api/auth/sessions`

Header: `Authorization: Bearer <accessToken>`

Response (`200 OK`):
```json
[
  {
    "id": "a7d2c1b0-...",
    "createdAtUtc": "2026-12-19T13:00:00Z",
    "expiresAtUtc": "2026-12-26T13:00:00Z",
    "isActive": true
  }
]
```

### Logout — `POST /api/auth/logout`

Header:
```text
Authorization: Bearer <accessToken>
```

Request:
```json
{
  "refreshToken": "<refreshToken>"
}
```

Response: `204 No Content`.

### Logout All Sessions — `POST /api/auth/logout-all`

Header: `Authorization: Bearer <accessToken>`

Response (`200 OK`):
```json
{
  "revokedSessionsCount": 2
}
```

### Error Format (`401 Unauthorized`, `application/problem+json`)

```json
{
  "title": "Unauthorized",
  "status": 401,
  "detail": "Authentication is required to access this resource.",
  "instance": "/api/users/me",
  "traceId": "00-..."
}
```

## Running Tests

```bash
dotnet test
```

The integration test suite (`tests/AuthApi.Tests`) covers health checks, OpenAPI/Swagger/Scalar docs endpoints, registration (including BCrypt hashing verification and duplicate email handling), uniform login errors, protected route authorization, profile updates, refresh token rotation, reuse detection, and logout revocation.

---

## Azərbaycanca

**.NET 10**, **ASP.NET Core Web API**, **Entity Framework Core 10**, **PostgreSQL**, **BCrypt** və **JWT Bearer** autentifikasiyası ilə qurulmuş istifadəçi autentifikasiya və hesab idarəetmə REST API-si (NV ProjectLab — Backend Tapşırıq 3).

### Əsas Xüsusiyyətlər

- **Qeydiyyat və Giriş (Register / Login)**: Email avtomatik olaraq kiçik hərflərə çevrilir və təkrar qeydiyyat `409 Conflict` ilə bloklanır.
- **Şifrə Təhlükəsizliyi**: Şifrələr `BCrypt.Net-Next` ilə hash olunur; `passwordHash` heç bir API cavabında qaytarılmır.
- **Eyni Tipli Giriş Xətası**: Yanlış email və ya şifrə zamanı eyni `401 Invalid email or password.` cavabı qaytarılır (istifadəçi mövcudluğunun aşkarlanmasının qarşısını alır).
- **JWT Access Token**: HMAC-SHA256 ilə imzalanmış qısa ömürlü tokenlər (`sub`, `email`, `name`, `jti`), issuer/audience/müddət/imza yoxlaması ilə.
- **Refresh Token Rotation və Təkrar İstifadə Aşkarlanması**: Refresh tokenlər bazada yalnız SHA-256 hash kimi saxlanılır. Hər yeniləmədə köhnə token ləğv edilir; ləğv edilmiş token təkrar istifadə edilərsə, həmin istifadəçinin bütün aktiv sessiyaları ləğv olunur.
- **Qorunan Endpoint-lər və Hesab İdarəetməsi**: `Authorization: Bearer <accessToken>` tələb edən marşrutlar, istifadəçi siyahısı (axtarış və səhifələmə ilə), aktiv sessiyalar, şifrə dəyişmə, bütün cihazlardan çıxış və hesabın silinməsi.
- **Rate Limiting**: `register`, `login` və `refresh` endpoint-lərində IP üzrə sorğu məhdudiyyəti (`429 Too Many Requests`).
- **Standart Xəta Formatı**: Bütün xətalar RFC 7807 `ProblemDetails` (`application/problem+json`) formatında `traceId` ilə qaytarılır.
- **İnteraktiv Sənədlər**: OpenAPI v1 (`/openapi/v1.json`), **Scalar UI** (`/scalar/v1`) və **Swagger UI** (`/swagger`).

### İstifadə Olunan Texnologiyalar

- **.NET 10** (`net10.0`) — ASP.NET Core Web API
- **Entity Framework Core 10** + **Npgsql** (PostgreSQL)
- **JWT Bearer Authentication** & **BCrypt.Net-Next**
- **OpenAPI** + **Scalar.AspNetCore** + **Swashbuckle Swagger UI**
- **Docker** & **Docker Compose** (PostgreSQL 18 + API)
- **xUnit** + **Microsoft.AspNetCore.Mvc.Testing** + EF Core InMemory
- **Postman Collection** (`postman/AuthApi.postman_collection.json`)

### Sürətli Başlatma

Həm Docker, həm də lokal rejimdə API **`http://localhost:5081`** ünvanında işləyir.

#### Variant A: Docker Compose ilə (Tövsiyə olunur)

PostgreSQL 18-i başladır, bazanın hazır olmasını gözləyir, EF Core migration-larını avtomatik tətbiq edir (`AUTO_MIGRATE=true`) və API-ni işə salır:

```bash
docker compose up --build
```

*(Əgər `5432` portu məşğuldursa: `POSTGRES_PORT=5433 docker compose up --build`.)*

Dayandırmaq üçün:

```bash
docker compose down
```

#### Variant B: Lokal İşə Salma (.NET 10 SDK + PostgreSQL)

1. Lokal PostgreSQL-iniz fərqli port və ya şifrə istifadə edirsə, `src/AuthApi/appsettings.Development.json` faylını yaradın (`.gitignore` daxilindədir, Git-ə getmir) və ya `ConnectionStrings__DefaultConnection` mühit dəyişənini təyin edin ([`.env.example`](.env.example) faylına baxın):

   ```json
   {
     "ConnectionStrings": {
       "DefaultConnection": "Host=localhost;Port=5432;Database=auth_api;Username=postgres;Password=your-password"
     }
   }
   ```

2. Alətləri bərpa edin və migration-ları tətbiq edin:

   ```bash
   dotnet tool restore
   dotnet ef database update --project src/AuthApi --startup-project src/AuthApi
   ```

3. API-ni başladın (brauzerdə avtomatik olaraq `http://localhost:5081/scalar/v1` açılır):

   ```bash
   dotnet run --project src/AuthApi
   ```

### İnteraktiv Sənədlər və Postman

- **Scalar UI:** `http://localhost:5081/scalar/v1`
- **Swagger UI:** `http://localhost:5081/swagger`
- **OpenAPI JSON:** `http://localhost:5081/openapi/v1.json`
- **Postman Collection:** [`postman/AuthApi.postman_collection.json`](postman/AuthApi.postman_collection.json) faylını import edin (`Register`, `Login` və `Refresh` cavablarından sonra `accessToken`, `refreshToken` və `userId` avtomatik saxlanılır).

### API Endpoint-ləri

| Metod | Endpoint | Auth | Təsvir | Status Kodları |
| :--- | :--- | :--- | :--- | :--- |
| `GET` | `/health` | Açıq | API və PostgreSQL bağlantı yoxlaması | `200`, `503` |
| `POST` | `/api/auth/register` | Açıq | Yeni istifadəçi qeydiyyatı, BCrypt hash və tokenlər qaytarır | `201`, `400`, `409`, `429` |
| `POST` | `/api/auth/login` | Açıq | Email/şifrə yoxlaması, `lastLoginAtUtc` yeniləyir və tokenlər qaytarır | `200`, `400`, `401`, `429` |
| `POST` | `/api/auth/refresh` | Açıq | Etibarlı refresh token-i yeniləyir (rotation) və yeni token cütü verir | `200`, `400`, `401`, `429` |
| `GET` | `/api/auth/sessions` | **Bearer JWT** | Cari istifadəçinin aktiv refresh token sessiyalarını göstərir | `200`, `401` |
| `POST` | `/api/auth/logout` | **Bearer JWT** | Göndərilən refresh token-i ləğv edir | `204`, `400`, `401` |
| `POST` | `/api/auth/logout-all` | **Bearer JWT** | Cari istifadəçinin bütün aktiv sessiyalarını ləğv edir | `200`, `401` |
| `GET` | `/api/users` | **Bearer JWT** | Qeydiyyatdan keçmiş istifadəçilərin axtarış və səhifələmə ilə siyahısı | `200`, `400`, `401` |
| `GET` | `/api/users/{id}` | **Bearer JWT** | ID-yə görə istifadəçinin açıq profilini qaytarır | `200`, `401`, `404` |
| `GET` | `/api/users/me` | **Bearer JWT** | Daxil olmuş istifadəçinin öz profilini qaytarır | `200`, `401`, `404` |
| `PATCH` | `/api/users/me` | **Bearer JWT** | Daxil olmuş istifadəçinin `fullName` məlumatını yeniləyir | `200`, `400`, `401`, `404` |
| `PUT` | `/api/users/me/password` | **Bearer JWT** | Şifrəni dəyişir və bütün aktiv sessiyaları ləğv edir | `204`, `400`, `401`, `404` |
| `DELETE` | `/api/users/me` | **Bearer JWT** | Şifrəni təsdiqlədikdən sonra hesabı həmişəlik silir | `204`, `400`, `401`, `404` |

### Testlərin İşə Salınması

```bash
dotnet test
```

İnteqrasiya testləri (`tests/AuthApi.Tests`) health yoxlamasını, OpenAPI/Swagger/Scalar sənədlərini (bütün qorunan endpoint-lərdə `Bearer` tələbi daxil), qeydiyyat/BCrypt yoxlamasını, giriş xətalarını, istifadəçi siyahısını, şifrə dəyişməsini, hesabın silinməsini, refresh token rotation və təkrar istifadə aşkarlanmasını, həmçinin `logout`/`logout-all` əməliyyatlarını əhatə edir.
