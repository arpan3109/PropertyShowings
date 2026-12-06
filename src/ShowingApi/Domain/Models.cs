namespace ShowingApi.Domain;

public enum BookingStatus { Confirmed, Cancelled, Attended, NoShow }

public enum Actor { Owner, Renter }

public class Slot
{
    public Guid Id { get; set; }
    public string PropertyId { get; set; } = "";
    public DateTime StartsAt { get; set; }          // always UTC
    public int DurationMinutes { get; set; }
    public int Capacity { get; set; }
    /// <summary>Seats used by Confirmed bookings. Invariant: 0 &lt;= BookedSeats &lt;= Capacity.</summary>
    public int BookedSeats { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Booking
{
    public Guid Id { get; set; }
    public Guid SlotId { get; set; }
    public Slot Slot { get; set; } = null!;
    public string RenterEmail { get; set; } = "";   // normalised to lower case
    public int PartySize { get; set; }
    public BookingStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class BookingHistoryEntry
{
    public int Id { get; set; }
    public Guid BookingId { get; set; }
    public BookingStatus? FromStatus { get; set; }  // null for the initial "created" entry
    public BookingStatus ToStatus { get; set; }
    public DateTime At { get; set; }
    public Actor Actor { get; set; }
    public string? Reason { get; set; }
}
