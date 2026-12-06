using MediatR;
using Microsoft.EntityFrameworkCore;
using ShowingApi.Common;
using ShowingApi.Data;

namespace ShowingApi.Features.Slots;

/// <summary>Query: filtered, paged list of slots ordered by start time, with seats remaining.</summary>
public record ListSlotsQuery(string? PropertyId, DateTimeOffset? From, DateTimeOffset? To, int? Page, int? PageSize)
    : IRequest<PagedResult<SlotDto>>;

public class ListSlotsHandler(ShowingDbContext db) : IRequestHandler<ListSlotsQuery, PagedResult<SlotDto>>
{
    public async Task<PagedResult<SlotDto>> Handle(ListSlotsQuery req, CancellationToken ct)
    {
        var page = req.Page ?? 1;
        var size = req.PageSize ?? 20;
        var errors = new List<string>();
        if (page < 1) errors.Add("page must be 1 or greater.");
        if (size is < 1 or > 100) errors.Add("pageSize must be between 1 and 100.");
        if (req.From is not null && req.To is not null && req.From > req.To) errors.Add("from must not be after to.");
        Validation.ThrowIfAny(errors);

        var q = db.Slots.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.PropertyId))
        {
            var pid = req.PropertyId.Trim();
            q = q.Where(s => s.PropertyId == pid);
        }
        if (req.From is not null) { var f = req.From.Value.UtcDateTime; q = q.Where(s => s.StartsAt >= f); }
        if (req.To is not null) { var t = req.To.Value.UtcDateTime; q = q.Where(s => s.StartsAt <= t); }

        var total = await q.CountAsync(ct);
        var slots = await q.OrderBy(s => s.StartsAt).ThenBy(s => s.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);

        return new PagedResult<SlotDto>(slots.Select(s => s.ToDto()).ToList(), page, size, total);
    }
}
