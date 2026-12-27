using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Data;

namespace SecurityAudit.Features;

public sealed record Paged<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record Person(Guid Id, string Name);

public sealed record Created(Guid Id);

/// <summary>A named choice in the address of a list, spelled as in the JSON (inProgress). The framework itself accepts only the C# spelling there.</summary>
public readonly record struct Choice<T>(T Value)
    where T : struct, Enum
{
    [SuppressMessage("Design", "CA1000", Justification = "The framework looks for this method on the type.")]
    public static bool TryParse(string? text, out Choice<T> choice)
    {
        foreach (var value in Enum.GetValues<T>())
        {
            if (JsonNamingPolicy.CamelCase.ConvertName(value.ToString()) == text)
            {
                choice = new(value);
                return true;
            }
        }
        choice = default;
        return false;
    }
}

public static class Common
{
    public const int MaxPageSize = 200;

    /// <summary>Has to be named in every ILIKE: without it Npgsql turns escaping off.</summary>
    public const string EscapeCharacter = "\\";

    public static async Task<Paged<T>> PageAsync<T>(this IQueryable<T> query, int? page, int? pageSize, CancellationToken cancel)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, MaxPageSize);
        var number = Math.Clamp(page ?? 1, 1, 1_000_000);
        var total = await query.CountAsync(cancel);
        return new Paged<T>(await query.Skip((number - 1) * size).Take(size).ToListAsync(cancel), total, number, size);
    }

    public static IOrderedQueryable<T> Sort<T, TKey>(this IQueryable<T> query, Expression<Func<T, TKey>> key, bool descending) =>
        descending ? query.OrderByDescending(key) : query.OrderBy(key);

    /// <summary>A pattern for ILIKE that finds the text itself, also when it has wildcard characters.</summary>
    public static string? Pattern(string? search)
    {
        var text = (search ?? "").Trim();
        return text.Length == 0 ? null
            : $"%{(text.Length > 100 ? text[..100] : text).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
    }

    public static DateOnly Today(this TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public static DateTime UtcNow(this TimeProvider clock) => clock.GetUtcNow().UtcDateTime;

    /// <summary>The person must be a member of the current organisation.</summary>
    public static async Task<Guid?> MemberAsync(this AuditDb db, Guid? user, string field, CancellationToken cancel) =>
        user is null || await db.Memberships.AnyAsync(m => m.UserId == user, cancel) ? user
            : throw AppException.Invalid(field, "This person is not a member of the organisation.");

    /// <summary>Makes the save fail when someone else has changed the row after this version was read.</summary>
    public static void Expect<T>(this AuditDb db, T entity, uint version)
        where T : class =>
        db.Entry(entity).Property("RowVersion").OriginalValue = version;

    public static DateOnly? CheckDate(DateOnly? date, string field) =>
        date is { Year: < 2000 or > 2100 } ? throw AppException.Invalid(field, "The year must be between 2000 and 2100.") : date;
}

public static class Scoring
{
    /// <summary>Weighted share of the applicable, assessed controls: met counts fully, partial by half. Null when nothing is assessed.</summary>
    public static decimal? Score(IEnumerable<(ControlResult Result, int Weight)> controls)
    {
        decimal points = 0;
        var weights = 0;
        foreach (var (result, weight) in controls)
        {
            if (result is ControlResult.Met or ControlResult.Partial or ControlResult.NotMet)
            {
                weights += weight;
                points += result == ControlResult.Met ? weight : result == ControlResult.Partial ? weight / 2m : 0;
            }
        }
        return weights == 0 ? null : Math.Round(points * 100 / weights, 1, MidpointRounding.AwayFromZero);
    }
}
