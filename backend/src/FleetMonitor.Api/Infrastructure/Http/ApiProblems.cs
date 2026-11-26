using Microsoft.AspNetCore.Http.HttpResults;

namespace FleetMonitor.Api.Infrastructure.Http;

// Shared error responses, so the same situation always produces the same body.
public static class ApiProblems
{
    // Used for "does not exist" AND "exists but not visible to you": the bodies must be identical
    // so a client cannot probe which vehicles exist. Same body as the framework's own 404.
    public static ProblemHttpResult NotFound() => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound);

    public static ProblemHttpResult Forbidden() => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden);

    public static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    // Enum.TryParse also accepts numbers ("1") and undefined values; only accept the names.
    public static bool TryParseEnum<TEnum>(string? value, out TEnum? result) where TEnum : struct, Enum
    {
        result = null;
        if (value is null)
            return true; // not given: no filter
        if (int.TryParse(value, out _) || !Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed))
            return false;
        result = parsed;
        return true;
    }
}
