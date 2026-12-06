using MediatR;
using Microsoft.EntityFrameworkCore;
using ShowingApi.Common;
using ShowingApi.Data;
using ShowingApi.Domain;

namespace ShowingApi.Features.Bookings;

/// <summary>Query: every state change of a booking, oldest first.</summary>
public record GetBookingHistoryQuery(Guid BookingId) : IRequest<IReadOnlyList<HistoryDto>>;

public class GetBookingHistoryHandler(ShowingDbContext db) : IRequestHandler<GetBookingHistoryQuery, IReadOnlyList<HistoryDto>>
{
    public async Task<IReadOnlyList<HistoryDto>> Handle(GetBookingHistoryQuery req, CancellationToken ct)
    {
        if (!await db.Bookings.AnyAsync(b => b.Id == req.BookingId, ct))
            throw new DomainException(ErrorKind.NotFound, "Booking not found.");

        var rows = await db.History.AsNoTracking()
            .Where(h => h.BookingId == req.BookingId).OrderBy(h => h.Id).ToListAsync(ct);

        return rows.Select(h => h.ToDto()).ToList();
    }
}
