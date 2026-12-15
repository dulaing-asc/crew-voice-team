# Api Layer: Minimal API Endpoints: Complete Reference

---

## 1. File structure

```
backend/src/Modules/<Module>/<Module>.Api/
  <Module>Endpoints.cs     ← all routes for this module + request/response records
  AssemblyReference.cs
```

One file per module (split into `<Module>EmployeeEndpoints.cs` / `<Module>HrEndpoints.cs` if it grows past ~200 lines, still one public `Map<Module>Endpoints()`).

---

## 2. Endpoint file skeleton

```csharp
using BuildingBlocks.Api;
using BuildingBlocks.Api.Authorization;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Surveys.Application.Surveys.CreateSurvey;
using Surveys.Application.Surveys.GetSurveys;

namespace Surveys.Api;

public static class SurveysEndpoints
{
    public static IEndpointRouteBuilder MapSurveysEndpoints(this IEndpointRouteBuilder app)
    {
        // HR group under /api/hr/* (D-8)
        var hr = app.MapGroup("/api/hr/surveys")
            .WithTags(Tags.Surveys)
            .RequireAuthorization(Policies.Hr);

        hr.MapGet("/", async Task<Results<Ok<List<SurveySummaryResponse>>, ProblemHttpResult>> (
            ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetSurveysQuery(), ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
        })
        .WithSummary("List surveys");

        hr.MapPost("/", async Task<Results<Created<IdResponse>, ProblemHttpResult>> (
            CreateSurveyRequest request, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(
                new CreateSurveyCommand(request.Title, request.Description, request.Kind, request.RatingScale), ct);
            return result.IsSuccess
                ? TypedResults.Created($"/api/hr/surveys/{result.Value}", new IdResponse(result.Value))
                : result.ToProblem();
        })
        .WithSummary("Create a survey");

        return app;
    }
}

public sealed record CreateSurveyRequest(string Title, string? Description, SurveyKind Kind, int RatingScale);
public sealed record IdResponse(Guid Id);
```

---

## 3. Route groups and authorization

| Group | Policy | Who | Examples (diagram A) |
|---|---|---|---|
| Employee | `Policies.Employee` | Any signed-in employee | `GET /api/me`, `GET /api/surveys/open`, `POST /api/surveys/{surveyId}/rounds/{roundId}/responses`, `GET /api/surveys/{surveyId}/rounds/{roundId}/participation`, `POST /api/feedback`, `GET /api/feedback/mine` |
| HR | `Policies.Hr` | HR app role (value pending, D-2) | `POST /api/hr/surveys`, `GET /api/hr/surveys/{id}/results`, `GET /api/hr/feedback/inbox`, `POST /api/hr/feedback/{itemId}/reply` |
| Health | `AllowAnonymous()` | Platform probes | `GET /api/health` (returns no data) |

- `Policies` live in `BuildingBlocks.Api.Authorization`; policy and role setup is in `crewvoice-dotnet-authentication`.
- The Host sets a **fallback policy** that requires an authenticated user, so a forgotten `RequireAuthorization` still denies anonymous callers. Tests assert every endpoint has an explicit policy.
- Two modules may share a URL prefix (`/api/surveys` for the Surveys and Responses employee routes). Each module still maps only its own endpoints.
- HR Admin (`/api/admin/*`, audit log read-only) uses `Policies.HrAdmin`; HR cannot call it.

### Resource checks (beyond roles)

| Resource | Check | On failure |
|---|---|---|
| Feedback item (employee) | Item id is in the caller's decrypted owner index | `404` |
| Round results (HR) | Round closed and `response_count ≥ MinimumGroupSize` | `200` with `released: false`, no numbers |
| Survey submission (employee) | Round open; not already answered | `400` / `409` |

The check lives in the handler (Application), not in the endpoint.

---

## 4. Result → HTTP mapping

`BuildingBlocks.Api.ResultExtensions`:

```csharp
public static class ResultExtensions
{
    public static ProblemHttpResult ToProblem(this Result result)
    {
        if (result.IsSuccess) throw new InvalidOperationException("Cannot map a successful result to a problem.");
        var error = result.Error;
        var status = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status500InternalServerError
        };
        return TypedResults.Problem(
            statusCode: status,
            title: error.Code,                // e.g. "Responses.AlreadyAnswered"
            detail: error.Description,        // fixed text, no request values
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}
```

| Scenario | Result |
|---|---|
| Query found | `TypedResults.Ok(dto)` |
| Command created a resource (HR side) | `TypedResults.Created(location, new IdResponse(id))` |
| Command succeeded, nothing to return | `TypedResults.NoContent()` |
| Employee submission succeeded | `TypedResults.NoContent()`: no staging id, no participation id |
| `ErrorType.Validation` / FluentValidation failure | `400` ProblemDetails |
| `ErrorType.NotFound` (incl. "not yours") | `404` |
| `ErrorType.Conflict` (already answered, one reply per item) | `409` |
| Unhandled exception | `500` via `UseExceptionHandler` + `AddProblemDetails`, no exception message in the body |

```csharp
// Host
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
{
    ctx.ProblemDetails.Extensions.Remove("exception");   // never leak exception text
    ctx.ProblemDetails.Instance = null;                  // path may contain ids
});
app.UseExceptionHandler();
```

Never `throw` from endpoints for expected failures.

---

## 5. Employee submission endpoint (Responses)

```csharp
public static class ResponsesEndpoints
{
    public static IEndpointRouteBuilder MapResponsesEndpoints(this IEndpointRouteBuilder app)
    {
        var employee = app.MapGroup("/api/surveys/{surveyId:guid}/rounds/{roundId:guid}")
            .WithTags(Tags.Responses)
            .RequireAuthorization(Policies.Employee);

        employee.MapPost("/responses", async Task<Results<NoContent, ProblemHttpResult>> (
            Guid surveyId, Guid roundId, SubmitResponseRequest request, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new SubmitResponseCommand(surveyId, roundId,
                request.Answers.Select(a => new AnswerInput(a.QuestionId, a.Rating, a.OptionId, a.Text)).ToList()), ct);
            return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
        })
        .WithSummary("Submit answers for an open round");

        employee.MapGet("/participation", async Task<Results<Ok<ParticipationStatusResponse>, ProblemHttpResult>> (
            Guid roundId, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetMyParticipationQuery(roundId), ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
        })
        .WithSummary("Have I answered this round?");

        var hr = app.MapGroup("/api/hr/surveys/{surveyId:guid}/results")
            .WithTags(Tags.Responses)
            .RequireAuthorization(Policies.Hr);

        hr.MapGet("/", async Task<Results<Ok<RoundResultsResponse>, ProblemHttpResult>> (
            Guid surveyId, Guid roundId, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GetRoundResultsQuery(surveyId, roundId), ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
        })
        .WithSummary("Round results (released only at the minimum group size)");

        return app;
    }
}

public sealed record SubmitResponseRequest(IReadOnlyList<AnswerRequest> Answers);
public sealed record AnswerRequest(Guid QuestionId, int? Rating, Guid? OptionId, string? Text);
public sealed record ParticipationStatusResponse(bool Answered);   // a boolean, never the key
```

---

## 6. Request and response records

```csharp
public sealed record SendFeedbackRequest(ItemType Type, string Text);
public sealed record MyItemResponse(Guid ItemId, string Type, DateOnly SentOn, string Text, bool Seen, ReplyResponse? Reply);
public sealed record ReplyResponse(string Text, DateOnly RepliedOn, bool Read);
```

**Rules:**
- `sealed record`; primitives, `Guid`, `DateOnly`, enums and nested records only.
- No domain entities; map in the handler.
- Never include: participation/owner keys, key versions, ciphertext, `oid`, UPN, email, the HR person's identity on employee-facing responses, timestamps finer than a date on employee-related data.
- Ids in URLs are resource ids (survey, round, item), never person-derived values.

---

## 7. OpenAPI metadata

```csharp
group.MapPost(...).WithSummary("...").WithDescription("...");
```

`Tags` is an internal static class per Api project:

```csharp
internal static class Tags
{
    internal const string Surveys = "Surveys";
    internal const string Responses = "Responses";
}
```

`Host.csproj` already references `Microsoft.AspNetCore.OpenApi`. Don't expose the OpenAPI document in production unless the team decides to.

---

## 8. Registering endpoints in the Host

```csharp
// backend/src/Host/Extensions/WebApplicationExtensions.cs
internal static class WebApplicationExtensions
{
    internal static WebApplication MapEndpoints(this WebApplication app)
    {
        app.MapIdentityEndpoints();
        app.MapSurveysEndpoints();
        app.MapResponsesEndpoints();
        app.MapFeedbackEndpoints();
        return app;
    }
}
```

`Host.csproj` must reference the module's `Api` project (it already references `Surveys.Api`, `Responses.Api`, `Identity.Api`, `Feedback.Api`).

---

## 9. Api project dependencies

| Reference | Allowed |
|---|---|
| Own module's `Application` | ✅ (commands, queries, DTOs) |
| Own module's `Contracts` | ✅ if needed |
| `BuildingBlocks` (`ResultExtensions`, `Policies`) | ✅ |
| `Microsoft.AspNetCore.App` framework reference | ✅ |
| Own `Domain` | ❌ use Application DTOs (enums used in requests are re-declared or exposed via Application) |
| Own `Infrastructure` | ❌ |
| Any other module's projects | ❌ |

---

## 10. Checklist: adding an endpoint

- [ ] Added under the right group (Employee or HR) with an explicit policy
- [ ] Request record at the bottom of the file; maps to the command/query in the lambda
- [ ] `CancellationToken` passed to `sender.Send`
- [ ] `TypedResults` + `ToProblem()`; no throws for expected failures
- [ ] Response contains nothing from the forbidden list (§6)
- [ ] `.WithSummary(...)`
- [ ] New module: `Map<Module>Endpoints()` in `WebApplicationExtensions.cs`, Api project referenced from `Host.csproj`
- [ ] API tests: success, each error code, 401, 403 (wrong role), 404 for someone else's resource, response body contains no keys or identifiers
