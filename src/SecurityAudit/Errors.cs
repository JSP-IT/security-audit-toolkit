using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SecurityAudit;

/// <summary>An answer other than success. The code is stable, and the user interface translates it.</summary>
public sealed class AppException(int status, string code, string message, IDictionary<string, string>? fields = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IDictionary<string, string>? Fields { get; } = fields;
    /// <summary>The values that belong to the text of the code, such as the row of a file.</summary>
    public IDictionary<string, string>? Values { get; private init; }

    public static AppException NotFound() => new(404, "not_found", "Not found.");
    public static AppException Forbidden(string message = "Your role does not allow this.") => new(403, "forbidden", message);
    public static AppException Conflict(string code, string message) => new(409, code, message);
    public static AppException Invalid(string field, string message) =>
        new(400, "invalid", message, new Dictionary<string, string> { [field] = message });

    /// <summary>What is wrong in the content of a file. The message is for programs and logs; people read the text of the code in their own language.</summary>
    public static AppException File(string code, string message, params (string Name, string Value)[] values) =>
        new(422, code, message) { Values = values.ToDictionary(v => v.Name, v => v.Value) };
}

public sealed class ErrorHandler(IProblemDetailsService problems, ILogger<ErrorHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var error = exception switch
        {
            AppException app => app,
            BadHttpRequestException { StatusCode: 413 } => new AppException(413, "too_large", "The file is too large."),
            BadHttpRequestException bad => new AppException(bad.StatusCode, "invalid", "The request is not valid."),
            InvalidDataException => new AppException(413, "too_large", "The file is too large."),
            DbUpdateConcurrencyException => AppException.Conflict("changed", "Someone else changed this at the same time. Reload it and try again."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
                AppException.Conflict("exists", "This already exists."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } } =>
                AppException.Conflict("in_use", "This is in use elsewhere."),
            _ => null,
        };
        if (error is null)
        {
            // The type and the place, not the message: a database message can carry the values of a row.
            // The method comes from the endpoint and not from the request: the sender can write anything as a method.
            // The feature still has the endpoint, which the middleware has already taken away from the context.
            var endpoint = httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint;
            log.LogError("Unhandled {Type} in {Method} {Route}{NewLine}{Trace}", exception.GetType().Name,
                string.Join(',', endpoint?.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? []),
                (endpoint as RouteEndpoint)?.RoutePattern.RawText, Environment.NewLine, exception.StackTrace);
            error = new AppException(500, "error", "The server could not handle the request.");
        }
        httpContext.Response.StatusCode = error.Status;
        var details = new ProblemDetails { Status = error.Status, Title = error.Message, Extensions = { ["code"] = error.Code } };
        if (error.Fields is not null)
        {
            details.Extensions["fields"] = error.Fields;
        }
        if (error.Values is { Count: > 0 })
        {
            details.Extensions["values"] = error.Values;
        }
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = details });
    }
}

/// <summary>Checks of text and numbers from requests.</summary>
public static class Check
{
    public static string Required(string? value, string field, int max)
    {
        var text = Optional(value, field, max);
        return text.Length > 0 ? text : throw AppException.Invalid(field, "This is required.");
    }

    public static string Optional(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length > max)
        {
            throw AppException.Invalid(field, $"At most {max} characters.");
        }
        // PostgreSQL text cannot hold NUL, and other control characters have no use in these fields.
        return text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))
            ? throw AppException.Invalid(field, "Control characters are not allowed.") : text;
    }

    public static int Range(int value, string field, int min, int max) =>
        value >= min && value <= max ? value : throw AppException.Invalid(field, $"A whole number from {min} to {max}.");

    public static T Defined<T>(T value, string field)
        where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw AppException.Invalid(field, "Unknown value.");

    public static string Language(string? value) =>
        value is "en" or "fi" ? value : throw AppException.Invalid("language", "The language is en or fi.");

    public static string Email(string? value)
    {
        var text = Required(value, "email", 254).ToLowerInvariant();
        var at = text.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at == text.LastIndexOf('@') && at < text.Length - 1 && !text.Any(char.IsWhiteSpace)
            ? text : throw AppException.Invalid("email", "This is not an email address.");
    }
}
