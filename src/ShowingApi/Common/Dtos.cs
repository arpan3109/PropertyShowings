namespace ShowingApi.Common;

// Request bodies for endpoints where part of the input comes from the route.
public record BookSlotRequest(string? RenterEmail, int? PartySize);
public record TransitionRequest(string? To, string? Reason, string? Actor);

// Responses
public record SlotDto(Guid Id, string PropertyId, DateTime StartsAt, int DurationMinutes, int Capacity, int BookedSeats, int SeatsRemaining);
public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
public record BookingDto(Guid Id, Guid SlotId, string RenterEmail, int PartySize, string Status, DateTime CreatedAt);
public record HistoryDto(string? From, string To, DateTime At, string Actor, string? Reason);
