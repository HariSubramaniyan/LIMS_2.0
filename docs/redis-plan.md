# Step 7: Redis idempotency store (IMPLEMENTED, Redis behaviour unverified)

Rules already accepted (docs/decisions.md #20): key `idem:{tenantNo}:{userNo}:{key}`; reserve with SET NX holding the request hash and an in-progress lease (proposed 2 minutes); store the response 24 hours after success; delete the key on failure; Redis unavailable means fail closed (503, nothing registered); Redis persistence (AOF) is an operations requirement; residual risk accepted (crash after the SQL commit and before the response is stored).

## Environment findings (read-only)
- Client library: StackExchange.Redis 2.7.27 is in the local NuGet cache (not yet approved for use here). `Microsoft.Extensions.Caching.StackExchangeRedis` 10.0.0 is also cached but is a cache abstraction and not needed.
- No Redis server is available: no `redis-server` or `redis-cli` on PATH, no Docker, no Redis or Memurai Windows service, nothing listening on port 6379. So the store cannot be run against a real Redis today.

## Design
- `RedisIdempotencyStore : IIdempotencyStore` in Registration.Infrastructure using `IConnectionMultiplexer` from configuration (`ConnectionStrings:Redis`, environment or secret store, never in source).
- `BeginAsync`: `SET key <json: owner token, request hash, state "in-progress"> NX EX 120`. If the set succeeds: Started. Otherwise read the existing value: same hash and state "done" returns Replay with the stored response; same hash and in-progress returns InProgress; different hash returns KeyReuse.
- `CompleteAsync`: replace the value with state "done" and the response, expiry 24 hours.
- `AbortAsync`: delete the key.
- Fail closed: any Redis exception from Begin surfaces as a service-unavailable error, never a registration without a reservation (needs a new `ErrorKind.DependencyUnavailable` mapped to 503 in the handler and API).
- Stored response contains only the response fields (IDs, bill number, amounts), no demographics. Keys contain no patient data.
- Not atomic: Complete and Abort do not check the owner token (a Lua compare-and-set would, but cannot be verified without a server). Window: a lease that expires while the original request is still running lets a second request reserve the key. Mitigation is the 2-minute lease versus normal request time; remaining risk documented.

## Files (all new unless noted)
`Registration.Infrastructure/RedisIdempotencyStore.cs`, `RedisOptions.cs`; `Registration.Application/Result.cs` (add `ErrorKind.DependencyUnavailable`) and `RegisterPatientHandler.cs` (map a Begin failure to it); `Registration.Api/Program.cs`, `appsettings.json` (placeholder), `RegistrationsController.cs` (503 mapping), `Placeholders.cs` (remove the idempotency placeholder); `Registration.Tests` unit tests with a fake key-value client; `Registration.Infrastructure.csproj` (package reference).

## Decisions needed
1. Approve StackExchange.Redis 2.7.27 (cached) as the client library.
2. A real server for verification: install Redis (Windows build, Memurai, or Docker) yourself, or tell me an existing instance; or accept that Step 7 is unit-tested only and mark the Redis behaviour UNVERIFIED. I will not install software without your explicit approval.
3. Accept the non-atomic Complete/Abort limitation, or require a Lua compare-and-set verified on a real server before relying on it.

## Status after implementation
- Package approved by the user: StackExchange.Redis 2.7.27. Decisions 2 and 3 were not answered, so the plan defaults were applied: no real server (UNVERIFIED), non-atomic Complete/Abort accepted as a documented limitation.
- Built as planned, with two deliberate differences: the stored value has no owner token (it is never checked), and Complete refuses to run when the reservation is gone instead of recreating it.
- `Microsoft.Extensions.Logging.Abstractions` 10.0.15 (cached) was added to the Application project so the handler can log failures after commit without patient data.
- 73 unit tests pass (14 new). The API builds.
- To verify for real: run a Redis server (you install or point me to one), then add a trial that reserves, completes, replays, aborts and lets a lease expire, including a kill of the server mid-request. Until then treat the Redis calls as untested.
