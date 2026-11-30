using Microsoft.EntityFrameworkCore;

namespace NexusWatch.Server.Data;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize)
{
    /// <summary>The same page with each item converted, for shaping a response or adding related data.</summary>
    public PagedResult<TOut> Map<TOut>(Func<T, TOut> convert) => new(Items.Select(convert).ToList(), Total, Page, PageSize);
}

public static class Paging
{
    public static (int Page, int Size) Normalize(int? page, int? pageSize) =>
        (Math.Clamp(page ?? 1, 1, 100_000), Math.Clamp(pageSize ?? 25, 1, 200));

    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Normalize(page, pageSize);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<T>(items, total, p, size);
    }

    /// <summary>Must be passed to ILike: without it the provider emits ESCAPE '', which disables escaping.</summary>
    public const string LikeEscape = "\\";

    /// <summary>Escapes user input for use inside a PostgreSQL ILIKE pattern.</summary>
    public static string Like(string term) => "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
