using MediatR;
using ShowingApi.Common;
using ShowingApi.Data;
using ShowingApi.Domain;

namespace ShowingApi.Features.Slots;

/// <summary>Command: owner publishes a showing slot. Bound directly from the request body.</summary>
public record CreateSlotCommand(string? PropertyId, DateTimeOffset? StartsAt, int? DurationMinutes, int? Capacity)
    : IRequest<SlotDto>;

public class CreateSlotHandler(ShowingDbContext db, TimeProvider clock) : IRequestHandler<CreateSlotCommand, SlotDto>
{
    public async Task<SlotDto> Handle(CreateSlotCommand req, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var errors = new List<string>();

        var propertyId = req.PropertyId?.Trim();
        if (string.IsNullOrEmpty(propertyId)) errors.Add("propertyId is required.");
        else if (propertyId.Length > 100) errors.Add("propertyId must be at most 100 characters.");

        if (req.StartsAt is null) errors.Add("startsAt is required.");
        else if (req.StartsAt.Value.UtcDateTime <= now) errors.Add("startsAt must be in the future.");

        if (req.DurationMinutes is not (>= 15 and <= 120)) errors.Add("durationMinutes must be between 15 and 120.");
        if (req.Capacity is not (>= 1 and <= 20)) errors.Add("capacity must be between 1 and 20.");
        Validation.ThrowIfAny(errors);

        var slot = new Slot
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId!,
            StartsAt = req.StartsAt!.Value.UtcDateTime,
            DurationMinutes = req.DurationMinutes!.Value,
            Capacity = req.Capacity!.Value,
            BookedSeats = 0,
            CreatedAt = now,
        };
        db.Slots.Add(slot);
        await db.SaveChangesAsync(ct);
        return slot.ToDto();
    }
}
