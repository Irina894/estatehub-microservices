# Практичне заняття №09 - автентифікація й авторизація (EstateHub)

> ⚠️ Код написано без компіляції (у середовищі немає .NET SDK). Перший `dotnet build` може показати дрібні помилки (імена API Duende 8 / Pulumi.Keycloak) - їх виправляють за повідомленням компілятора.

## Відповідність домену
У методичці Orders/Products/Payments; у EstateHub: **Deals** (заявки/угоди) = Orders, **Catalog** (об'єкти нерухомості) = Products, **Payments** - окремий сервіс-заглушка, **Reviews** - додатковий.

## Архітектура
```
Client ──► Gateway :5000 (валідує JWT, /auth, /users, /api/*) ──► Deals / Catalog / Reviews / Payments / Auth
                         Aggregator ──(Client Credentials)──► Deals/Catalog/Reviews
Видавці токенів: Auth.Api (ASP.NET Identity) · IdentityServer :5100 (Duende) · Keycloak :8080
```
Кожен сервіс приймає токен будь-якого з трьох видавців: policy scheme "Smart" вибирає JwtBearer за claim `iss`. Права перевіряє `[RequirePermission(Permissions.X.Y)]` (= `[Authorize(Policy=...)]`), обробник `PermissionAuthorizationHandler` читає: Keycloak (`authorization.permissions`, `resource_access.<svc>-api.roles`), IdentityServer (`scope`), власний JWT (ролі User/Admin).

## Запуск
1. `dotnet ef migrations add InitialIdentity --project Services/Auth/Auth.Api --context ApplicationDbContext --output-dir Migrations`
2. IdentityServer (3 контексти):
```
dotnet ef migrations add Init --project Platform.IdentityServer --context PersistedGrantDbContext -o Data/Migrations/PersistedGrant
dotnet ef migrations add Init --project Platform.IdentityServer --context ConfigurationDbContext -o Data/Migrations/Configuration
dotnet ef migrations add Init --project Platform.IdentityServer --context ApplicationDbContext -o Data/Migrations/Identity
```
3. `dotnet user-secrets set "Parameters:sql-password" "<пароль>" --project Platform.AppHost`
4. `dotnet run --project Platform.AppHost` (піднімає SQL, Postgres, Keycloak, всі сервіси).
5. Keycloak: `cd infra/keycloak && pulumi login --local && pulumi stack init dev && pulumi up`.
6. Postman: імпортувати `docs/lab09/EstateHub.Lab09.postman_collection.json`.

Тестові облікові записи: Platform `admin@estatehub.local / Admin123!`; IdentityServer `alice / bob`, `Pass123$`; Keycloak `alice.admin, john.manager, bob.user, greta.guest`, `Pass123$`.

## Матриця доступу (очікувані коди; `*` - авторизацію пройдено, далі 404/400 через тестовий id/тіло)
| Endpoint | Permission | admin | manager | user | guest |
|---|---|---|---|---|---|
| `GET /api/properties` | `catalog:read` | 200/201/204/404* | 200/201/204/404* | 200/201/204/404* | 200/201/204/404* |
| `POST /api/properties` | `catalog:create` | 200/201/204/404* | 200/201/204/404* | 200/201/204/404* | **403** |
| `PUT /api/properties/{id}` | `catalog:update` | 200/201/204/404* | 200/201/204/404* | **403** | **403** |
| `DELETE /api/properties/{id}` | `catalog:delete` | 200/201/204/404* | **403** | **403** | **403** |
| `GET /api/applications` | `deals:read` | 200/201/204/404* | 200/201/204/404* | 200/201/204/404* | **403** |
| `POST /api/applications` | `deals:create` | 200/201/204/404* | **403** | 200/201/204/404* | **403** |
| `PUT /api/applications/{id}` | `deals:update` | 200/201/204/404* | 200/201/204/404* | **403** | **403** |
| `DELETE /api/applications/{id}` | `deals:delete` | 200/201/204/404* | **403** | **403** | **403** |
| `GET /api/payments` | `payments:read` | 200/201/204/404* | **403** | **403** | **403** |
| `POST /api/payments/process` | `payments:process` | 200/201/204/404* | **403** | **403** | **403** |
| `POST /api/payments/refund` | `payments:refund` | 200/201/204/404* | **403** | **403** | **403** |
| `GET /api/reviews` | `reviews:read` | 200/201/204/404* | 200/201/204/404* | 200/201/204/404* | 200/201/204/404* |
| `POST /api/reviews` | `reviews:create` | 200/201/204/404* | **403** | 200/201/204/404* | **403** |
| `DELETE /api/reviews/{id}` | `reviews:delete` | 200/201/204/404* | 200/201/204/404* | **403** | **403** |

Фактичні коди занесіть сюди після запуску Runner у Postman (скріншот/таблиця) - це вимога здачі.

## Декодування JWT (jwt.io)
- Identity: claims `sub`, `email`, `role` (User/Admin).
- Client Credentials (aggregator_service): є `client_id`, `scope`, **немає `sub`**.
- Keycloak manager: `realm_access.roles` = [manager], `resource_access.deals-api.roles` = deals:read, deals:update, deals:approve ...; `authorization.permissions` - в RPT (grant `urn:ietf:params:oauth:grant-type:uma-ticket`).

## Контрольні питання (коротко)
- **Authentication vs Authorization**: хто ти / що тобі дозволено (401 vs 403).
- **Чому refresh у HttpOnly cookie**: JS (XSS) не може його прочитати; у БД лише SHA-256 хеш, ротація при кожному використанні, повторне використання старого = відкликання всіх.
- **Client Credentials**: сервіс↔сервіс без користувача, токен без `sub`.
- **PKCE**: public-клієнт (Swagger) не має секрету; code_verifier/challenge захищають від перехоплення code.
- **Scope vs Role**: scope - що дозволено клієнту/токену; role - що дозволено користувачу; permission = scope на ресурсі.
- **Infrastructure as Code (Pulumi)**: конфігурація Keycloak відтворювана одним `pulumi up`, а не кліками.

## Відомі ризики/обмеження
UI IdentityServer - мінімальний власний (не офіційний Quickstart), consent вимкнено; назви властивостей Pulumi.Keycloak та API Duende 8 не перевірено компіляцією; Keycloak `authorization` claim видається лише через UMA/RPT, у звичайному access token - client roles.
