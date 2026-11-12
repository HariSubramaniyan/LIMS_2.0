using Microsoft.AspNetCore.Authentication.JwtBearer;
using Registration.Api;
using Registration.Application;
using Registration.Infrastructure;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// Fail fast when identity is not configured. Values come from the environment or a secret store,
// never from source control. A development signing key (Development environment only; any other
// environment fails to start) replaces the authority so the page can be tried before the real login exists.
var devKey = DevAuth.KeyFromConfiguration(builder.Configuration["Auth:DevSigningKey"], builder.Environment.IsDevelopment());
var authority = builder.Configuration["Auth:Authority"];
var audience = builder.Configuration["Auth:Audience"];
if (devKey is null &&
    (string.IsNullOrWhiteSpace(authority) || authority.StartsWith('<') ||
     string.IsNullOrWhiteSpace(audience) || audience.StartsWith('<')))
{
    throw new InvalidOperationException("Auth:Authority and Auth:Audience must be configured.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        if (devKey is not null)
        {
            options.TokenValidationParameters = DevAuth.Parameters(devKey);
            return;
        }
        options.Authority = authority;
        options.Audience = audience;
        options.RequireHttpsMetadata = true;
    });
builder.Services.AddAuthorization();

// RegisterPatientValidator owns the validation rules and the error shape. Without this, MVC adds an implicit
// [Required] to every non-nullable reference property (for example an optional EncounterType declared as
// `string`) and answers 400 in a different format before the validator runs.
builder.Services.AddControllers(options =>
    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true);
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ICurrentUser, ClaimsCurrentUser>();
builder.Services.AddScoped<RegisterPatientHandler>();

// SQL adapters. The connection string comes from configuration (environment or secret store); startup
// fails when it is missing so the service never runs against an unintended database.
var connectionString = builder.Configuration[SqlOptions.SectionName];
if (string.IsNullOrWhiteSpace(connectionString) || connectionString.StartsWith('<'))
{
    throw new InvalidOperationException($"{SqlOptions.SectionName} must be configured.");
}
builder.Services.AddSingleton(new SqlOptions { ConnectionString = connectionString });
builder.Services.AddSingleton<ISqlConnectionSource, SqlConnectionSource>();
builder.Services.AddScoped<IPricingService, SqlPricingService>();
builder.Services.AddScoped<IDuplicateChecker, SqlDuplicateChecker>();
builder.Services.AddScoped<IRegistrationStore, SqlRegistrationStore>();
builder.Services.AddScoped<IServiceCatalog, SqlServiceCatalog>();
builder.Services.AddScoped<ServiceQueries>();

// Idempotency store. Redis is the default: a missing setting stops startup, an unreachable server does not
// (abortConnect is off) and every registration then fails closed with 503 because no reservation can be
// made. Idempotency:Backend=InMemory is a development stand-in and is refused outside Development.
var idempotencyBackend = IdempotencyBackendSetting.Resolve(
    builder.Configuration[IdempotencyBackendSetting.SectionName], builder.Environment.IsDevelopment());
if (idempotencyBackend == IdempotencyBackend.InMemory)
{
    builder.Services.AddSingleton<IIdempotencyKeyValue, InMemoryIdempotencyKeyValue>();
    Console.WriteLine("WARNING: development in-memory idempotency store in use; keys are lost on restart and not shared.");
}
else
{
    var redisConnection = builder.Configuration[RedisOptions.SectionName];
    if (string.IsNullOrWhiteSpace(redisConnection) || redisConnection.StartsWith('<'))
    {
        throw new InvalidOperationException($"{RedisOptions.SectionName} must be configured.");
    }
    var redisConfiguration = ConfigurationOptions.Parse(redisConnection);
    redisConfiguration.AbortOnConnectFail = false;
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConfiguration));
    builder.Services.AddSingleton<IIdempotencyKeyValue, RedisIdempotencyKeyValue>();
}
builder.Services.AddSingleton<IIdempotencyStore, KeyValueIdempotencyStore>();

// Fail-closed placeholder until the eventing step replaces it.
builder.Services.AddScoped<IEventPublisher, UnimplementedEventPublisher>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
