using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Registration.Application;

namespace Registration.Api;

[ApiController]
[Route("api/v1/services")]
[Authorize]
public sealed class ServicesController(ServiceQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string? search, CancellationToken ct)
    {
        var result = await queries.SearchAsync(search, ct);
        if (result.IsSuccess) return Ok(result.Value);

        var error = result.Error!;
        var status = error.Kind switch
        {
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.Validation => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status500InternalServerError,
        };
        var details = new ProblemDetails { Status = status, Title = error.Message };
        details.Extensions["code"] = error.Code;
        details.Extensions["correlationId"] = HttpContext.TraceIdentifier;
        if (error.Fields is not null) details.Extensions["errors"] = error.Fields;
        return new ObjectResult(details) { StatusCode = status };
    }
}
