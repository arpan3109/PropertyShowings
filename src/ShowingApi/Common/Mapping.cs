using ShowingApi.Domain;

namespace ShowingApi.Common;

public static class Mapping
{
    public static SlotDto ToDto(this Slot s) =>
        new(s.Id, s.PropertyId, s.StartsAt, s.DurationMinutes, s.Capacity, s.BookedSeats, s.Capacity - s.BookedSeats);

    public static BookingDto ToDto(this Booking b) =>
        new(b.Id, b.SlotId, b.RenterEmail, b.PartySize, b.Status.ToString(), b.CreatedAt);

    public static HistoryDto ToDto(this BookingHistoryEntry h) =>
        new(h.FromStatus?.ToString(), h.ToStatus.ToString(), h.At, h.Actor.ToString(), h.Reason);
}
