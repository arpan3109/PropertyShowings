using MediatR;
using Microsoft.EntityFrameworkCore;
using ShowingApi.Common;
using ShowingApi.Data;
using ShowingApi.Domain;

namespace ShowingApi.Features.Bookings;

/// <summary>Command: move a booking to a new state. BookingId comes from the route.</summary>
public record TransitionBookingCommand(Guid BookingId, string? To, string? Reason, string? Actor) : IRequest<BookingDto>;

public class TransitionBookingHandler(ShowingDbContext db, TimeProvider clock, WriteLock writeLock)
    : IRequestHandler<TransitionBookingCommand, BookingDto>
{
    public async Task<BookingDto> Handle(TransitionBookingCommand req, CancellationToken ct)
    {
        var errors = new List<string>();
        var to = Validation.ParseEnum<BookingStatus>(req.To, "to", errors);
        var actor = Validation.ParseEnum<Actor>(req.Actor, "actor", errors);
        if (req.Reason is { Length: > 500 }) errors.Add("reason must be at most 500 characters.");
        Validation.ThrowIfAny(errors);

        using var _ = await writeLock.AcquireAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;

        var booking = await db.Bookings.Include(b => b.Slot).FirstOrDefaultAsync(b => b.Id == req.BookingId, ct)
                      ?? throw new DomainException(ErrorKind.NotFound, "Booking not found.");

        var from = booking.Status;
        BookingRules.EnsureCanTransition(from, to!.Value, actor!.Value, booking.Slot.StartsAt, now);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        booking.Status = to.Value;
        db.History.Add(new BookingHistoryEntry
        {
            BookingId = booking.Id, FromStatus = from, ToStatus = to.Value,
            At = now, Actor = actor.Value, Reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim(),
        });
        await db.SaveChangesAsync(ct);

        if (to == BookingStatus.Cancelled)
        {
            var size = booking.PartySize;
            var slotId = booking.SlotId;
            var freed = await db.Slots
                .Where(s => s.Id == slotId && s.BookedSeats >= size)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.BookedSeats, x => x.BookedSeats - size), ct);
            if (freed == 0) throw new InvalidOperationException("Seat accounting out of sync; refusing to cancel.");
        }

        await tx.CommitAsync(ct);
        return booking.ToDto();
    }
}
