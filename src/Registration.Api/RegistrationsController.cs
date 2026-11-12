using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Registration.Application;

namespace Registration.Api;

[ApiController]
[Route("api/v1/registrations")]
[Authorize]
public sealed class RegistrationsController(
    RegisterPatientHandler handler,
    ICurrentUser user,
    IDuplicateChecker duplicates) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Register(
        [FromBody] RegisterPatientRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var result = await handler.HandleAsync(request, idempotencyKey, ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error!);
    }

    [HttpPost("price-preview")]
    public async Task<IActionResult> PricePreview(
        [FromBody] PricePreviewRequest request, [FromServices] ServiceQueries queries, CancellationToken ct)
    {
        var result = await queries.PreviewAsync(request, ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error!);
    }

    [HttpPost("duplicate-check")]
    public async Task<IActionResult> DuplicateCheck([FromBody] DuplicateCheckRequest request, CancellationToken ct)
    {
        var context = user.Context;
        if (context is null || !user.HasPermission(Permissions.DuplicateCheck))
            return Problem(new Error(ErrorKind.Forbidden, "forbidden", "Not allowed to check duplicates."));
        if (string.IsNullOrWhiteSpace(request.IdentifierType) || request.IdentifierType.Length > 50 ||
            string.IsNullOrWhiteSpace(request.IdentifierValue) || request.IdentifierValue.Length > 50)
            return Problem(new Error(ErrorKind.Validation, "validation-failed", "The request is not valid.",
                new Dictionary<string, string[]> { ["identifier"] = ["type and value are required, max length 50"] }));

        var outcome = await duplicates.CheckAsync(
            context, request.IdentifierType, request.IdentifierValue, request.ExistingSubjectNo, ct);
        return Ok(new DuplicateCheckResponse((int)outcome, outcome.ToString()));
    }

    private ObjectResult Problem(Error error)
    {
        var status = error.Kind switch
        {
            ErrorKind.Validation => StatusCodes.Status422UnprocessableEntity,
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.Duplicate => StatusCodes.Status409Conflict,
            ErrorKind.IdempotencyKeyReuse => StatusCodes.Status409Conflict,
            ErrorKind.IdempotencyInProgress => StatusCodes.Status409Conflict,
            ErrorKind.PricingUnavailable => StatusCodes.Status503ServiceUnavailable,
            ErrorKind.DependencyUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        };
        var details = new ProblemDetails { Status = status, Title = error.Message };
        details.Extensions["code"] = error.Code;
        details.Extensions["correlationId"] = HttpContext.TraceIdentifier;
        if (error.Fields is not null) details.Extensions["errors"] = error.Fields;
        return new ObjectResult(details) { StatusCode = status };
    }
}
