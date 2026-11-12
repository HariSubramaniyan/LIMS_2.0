using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Registration.Domain;

namespace Registration.Application;

public sealed class RegisterPatientHandler(
    ICurrentUser user,
    IPricingService pricing,
    IDuplicateChecker duplicates,
    IRegistrationStore store,
    IIdempotencyStore idempotency,
    IEventPublisher events,
    TimeProvider time,
    ILogger<RegisterPatientHandler> logger)
{
    public async Task<Result<RegistrationResponse>> HandleAsync(
        RegisterPatientRequest? request, string? idempotencyKey, CancellationToken ct)
    {
        var context = user.Context;
        if (context is null || !user.HasPermission(Permissions.Create))
            return Fail(ErrorKind.Forbidden, "forbidden", "Not allowed to register patients.");

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var fieldErrors = RegisterPatientValidator.Validate(request, today);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            fieldErrors = With(fieldErrors, "Idempotency-Key", "required");
        else if (idempotencyKey.Length > RegisterPatientValidator.MaxIdempotencyKeyLength)
            fieldErrors = With(fieldErrors, "Idempotency-Key", $"max length {RegisterPatientValidator.MaxIdempotencyKeyLength}");
        if (fieldErrors.Count > 0)
            return Result<RegistrationResponse>.Fail(
                new Error(ErrorKind.Validation, "validation-failed", "The request is not valid.", fieldErrors));

        var req = request!;
        var key = idempotencyKey!;

        // Fail closed: without a reservation no registration may happen.
        IdempotencyBegin begin;
        try
        {
            begin = await idempotency.BeginAsync(context, key, Hash(req), ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Idempotency store unavailable; registration refused.");
            return Fail(ErrorKind.DependencyUnavailable, "dependency-unavailable",
                "A required service is unavailable. Nothing was registered; try again later.");
        }

        switch (begin.Kind)
        {
            case IdempotencyBeginKind.Replay:
                return Result<RegistrationResponse>.Ok(begin.Replay!);
            case IdempotencyBeginKind.KeyReuse:
                return Fail(ErrorKind.IdempotencyKeyReuse, "idempotency-key-reuse",
                    "The Idempotency-Key was already used with a different request.");
            case IdempotencyBeginKind.InProgress:
                return Fail(ErrorKind.IdempotencyInProgress, "idempotency-in-progress",
                    "A request with this Idempotency-Key is still being processed.");
        }

        // From here the key is reserved: every exit must complete or abort it.
        PricedOrder order;
        StoredRegistration stored;
        try
        {
            var primary = req.Patient.Identifiers[0];
            var outcome = await duplicates.CheckAsync(
                context, primary.Type, primary.Value, req.Patient.ExistingSubjectNo, ct);
            if (outcome != DuplicateOutcome.None)
            {
                await TryAbortAsync(context, key);
                return Result<RegistrationResponse>.Fail(new Error(
                    ErrorKind.Duplicate, "duplicate", "A matching registration already exists.",
                    new Dictionary<string, string[]> { ["outcome"] = [((int)outcome).ToString()] }));
            }

            var priced = await pricing.PriceAsync(
                context,
                new PricingRequest(
                    req.Services, req.Visit.ReferralType, req.Visit.ReferringClientNo, req.Visit.DoctorNo, req.Visit.PriceListNo),
                ct);
            if (!priced.IsSuccess)
            {
                await TryAbortAsync(context, key);
                return Result<RegistrationResponse>.Fail(priced.Error!);
            }

            order = priced.Value!;
            if (req.Payment.Amount > order.Net)
            {
                await TryAbortAsync(context, key);
                return Result<RegistrationResponse>.Fail(new Error(
                    ErrorKind.Validation, "validation-failed", "The request is not valid.",
                    new Dictionary<string, string[]> { ["payment.amount"] = ["cannot exceed the net amount"] }));
            }

            stored = await store.RegisterAsync(context, req, order, ct);
        }
        catch (OperationCanceledException)
        {
            await TryAbortAsync(context, key);
            throw;
        }
        catch (Exception ex)
        {
            // The store commits fully or not at all, so the key can be retried. No details leave this layer.
            logger.LogError(ex, "Registration failed before commit.");
            await TryAbortAsync(context, key);
            return Fail(ErrorKind.Unexpected, "registration-failed", "The registration could not be completed.");
        }

        // The registration is committed. Nothing below may turn it into a failure.
        var response = new RegistrationResponse(
            stored.SubjectEncounterNo, stored.SubjectId, stored.EncounterId, stored.BillNo,
            order.Net, stored.PaidAmount, stored.DueAmount, stored.BarcodeStatus);

        try
        {
            await idempotency.CompleteAsync(context, key, response, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Accepted residual risk (docs/decisions.md #20): the key stays reserved until its lease expires.
            logger.LogError(ex, "Registration {EncounterNo} committed but its idempotency record could not be completed.",
                stored.SubjectEncounterNo);
        }

        try
        {
            await events.PublishAsync(
                new RegistrationCompleted(context.TenantNo, context.TenantBranchNo, stored.SubjectEncounterNo, time.GetUtcNow()),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Registration {EncounterNo} committed but its completion event was not published.",
                stored.SubjectEncounterNo);
        }

        return Result<RegistrationResponse>.Ok(response);
    }

    private async Task TryAbortAsync(TenantContext context, string key)
    {
        try
        {
            await idempotency.AbortAsync(context, key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The lease expiry releases the key; a retry is blocked as in-progress until then.
            logger.LogError(ex, "Idempotency key could not be released.");
        }
    }

    private static Result<RegistrationResponse> Fail(ErrorKind kind, string code, string message) =>
        Result<RegistrationResponse>.Fail(new Error(kind, code, message));

    private static IReadOnlyDictionary<string, string[]> With(
        IReadOnlyDictionary<string, string[]> errors, string field, string message)
    {
        var copy = errors.ToDictionary(kv => kv.Key, kv => kv.Value);
        copy[field] = [message];
        return copy;
    }

    private static string Hash(RegisterPatientRequest request) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
}
