using MediatR;
using Microsoft.EntityFrameworkCore;
using ShowingApi.Common;
using ShowingApi.Data;
using ShowingApi.Domain;

namespace ShowingApi.Features.Bookings;

/// <summary>Command: a renter books seats on a slot. SlotId comes from the route.</summary>
public record BookSlotCommand(Guid SlotId, string? RenterEmail, int? PartySize) : IRequest<BookingDto>;

public class BookSlotHandler(ShowingDbContext db, TimeProvider clock, WriteLock writeLock)
    : IRequestHandler<BookSlotCommand, BookingDto>
{
    public async Task<BookingDto> Handle(BookSlotCommand req, CancellationToken ct)
    {
        var errors = new List<string>();
        var email = Validation.NormaliseEmail(req.RenterEmail);
        if (email is null) errors.Add("renterEmail must be a valid email address.");
        if (req.PartySize is not (>= 1 and <= 6)) errors.Add("partySize must be between 1 and 6.");
        Validation.ThrowIfAny(errors);
        var party = req.PartySize!.Value;
        var slotId = req.SlotId;

        using var _ = await writeLock.AcquireAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;

        var slot = await db.Slots.AsNoTracking().FirstOrDefaultAsync(s => s.Id == slotId, ct)
                   ?? throw new DomainException(ErrorKind.NotFound, "Slot not found.");

        if (slot.StartsAt <= now)
            throw new DomainException(ErrorKind.Conflict, "This slot has already started and can no longer be booked.");

        // Friendly pre-check; the partial unique index is what actually guarantees it.
        if (await db.Bookings.AnyAsync(b => b.SlotId == slotId && b.RenterEmail == email && b.Status == BookingStatus.Confirmed, ct))
            throw new DomainException(ErrorKind.Conflict, "This renter already has an active booking for this slot.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Atomic "reserve seats if they fit": the check and the write are one SQL statement,
        // so two concurrent requests can never both take the last seats.
        var reserved = await db.Slots
            .Where(s => s.Id == slotId && s.BookedSeats + party <= s.Capacity)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.BookedSeats, x => x.BookedSeats + party), ct);

        if (reserved == 0)
            throw new DomainException(ErrorKind.Conflict, "Not enough seats left on this slot.");

        var booking = new Booking
        {
            Id = Guid.NewGuid(), SlotId = slotId, RenterEmail = email!, PartySize = party,
            Status = BookingStatus.Confirmed, CreatedAt = now,
        };
        db.Bookings.Add(booking);
        db.History.Add(new BookingHistoryEntry
        {
            BookingId = booking.Id, FromStatus = null, ToStatus = BookingStatus.Confirmed,
            At = now, Actor = Actor.Renter, Reason = "Booking created",
        });

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Unique-index violation (duplicate active booking). Disposing tx rolls the seats back.
            throw new DomainException(ErrorKind.Conflict, "This renter already has an active booking for this slot.");
        }

        return booking.ToDto();
    }
}
