using Microsoft.EntityFrameworkCore;

namespace SmartLab.BLL.Common;

public class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasPrevious => PageNumber > 1;
    public bool HasNext => PageNumber < TotalPages;

    public static async Task<PagedResult<T>> CreateAsync(IQueryable<T> query, PageParams paging, CancellationToken ct = default)
    {
        var pageSize = Math.Clamp(paging.Size, 1, 5000);
        var pageNumber = Math.Clamp(paging.Page, 1, int.MaxValue / pageSize);

        var total = await query.CountAsync(ct);
        var items = await query.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        return new PagedResult<T> { Items = items, PageNumber = pageNumber, PageSize = pageSize, TotalCount = total };
    }
}
