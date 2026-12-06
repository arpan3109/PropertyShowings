namespace ShowingApi.Domain;

/// <summary>
/// Pure state-machine rules (no I/O) so they are trivial to unit test.
///   Confirmed -> Cancelled  : renter or owner, only BEFORE the slot starts
///   Confirmed -> Attended   : owner only, only AT/AFTER the slot start
///   Confirmed -> NoShow     : owner only, only AT/AFTER the slot start
///   Cancelled / Attended / NoShow are final.
/// </summary>
public static class BookingRules
{
    public static void EnsureCanTransition(
        BookingStatus from, BookingStatus to, Actor actor, DateTime slotStartsAtUtc, DateTime nowUtc)
    {
        if (from != BookingStatus.Confirmed)
            throw Conflict($"Booking is {from} which is a final state; it cannot change to {to}.");

        var slotStarted = nowUtc >= slotStartsAtUtc;

        switch (to)
        {
            case BookingStatus.Cancelled:
                if (slotStarted) throw Conflict("A booking can only be cancelled before the slot starts.");
                break;

            case BookingStatus.Attended:
            case BookingStatus.NoShow:
                if (actor != Actor.Owner) throw Conflict($"Only the owner can mark a booking as {to}.");
                if (!slotStarted) throw Conflict($"A booking can only be marked {to} after the slot has started.");
                break;

            default:
                throw Conflict($"Transition from {from} to {to} is not allowed.");
        }
    }

    private static DomainException Conflict(string m) => new(ErrorKind.Conflict, m);
}
