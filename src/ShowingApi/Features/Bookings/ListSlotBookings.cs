using MediatR;
using Microsoft.EntityFrameworkCore;
using ShowingApi.Common;
using ShowingApi.Data;
using ShowingApi.Domain;

namespace ShowingApi.Features.Bookings;

/// <summary>
/// Query: the owner's view of a slot. Lists its bookings (with the booking ids needed to call /transitions),
/// optionally filtered by status, oldest booking first, paged.
/// </summary>
public record ListSlotBookingsQuery(Guid SlotId, string? Status, int? Page, int? PageSize)
    : IRequest<PagedResult<BookingDto>>;

public class ListSlotBookingsHandler(ShowingDbContext db) : IRequestHandler<ListSlotBookingsQuery, PagedResult<BookingDto>>
{
    public async Task<PagedResult<BookingDto>> Handle(ListSlotBookingsQuery req, CancellationToken ct)
    {
        var page = req.Page ?? 1;
        var size = req.PageSize ?? 20;
        var errors = new List<string>();
        if (page < 1) errors.Add("page must be 1 or greater.");
        if (size is < 1 or > 100) errors.Add("pageSize must be between 1 and 100.");

        BookingStatus? status = null;
        if (!string.IsNullOrWhiteSpace(req.Status))
            status = Validation.ParseEnum<BookingStatus>(req.Status, "status", errors);
        Validation.ThrowIfAny(errors);

        if (!await db.Slots.AnyAsync(s => s.Id == req.SlotId, ct))
            throw new DomainException(ErrorKind.NotFound, "Slot not found.");

        var q = db.Bookings.AsNoTracking().Where(b => b.SlotId == req.SlotId);
        if (status is not null)
        {
            var st = status.Value;
            q = q.Where(b => b.Status == st);
        }

        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(b => b.CreatedAt).ThenBy(b => b.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);

        return new PagedResult<BookingDto>(rows.Select(b => b.ToDto()).ToList(), page, size, total);
    }
}
