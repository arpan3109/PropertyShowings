using MediatR;
using Microsoft.Extensions.DependencyInjection;
using ShowingApi.Domain;
using ShowingApi.Features.Bookings;
using ShowingApi.Features.Slots;
using Xunit;

namespace ShowingApi.Tests;

/// <summary>Sends commands/queries straight through MediatR (handlers + pipeline), skipping HTTP.</summary>
public class MediatRHandlerTests
{
    [Fact]
    public async Task CreateSlot_with_invalid_values_throws_validation_error()
    {
        using var f = new ApiFactory();
        using var scope = f.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            sender.Send(new CreateSlotCommand("p1", f.Clock.GetUtcNow().AddDays(1), 10, 5)));
        Assert.Equal(ErrorKind.Validation, ex.Kind);
    }

    [Fact]
    public async Task Book_then_overbook_then_cancel_frees_seats()
    {
        using var f = new ApiFactory();
        using var scope = f.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var slot = await sender.Send(new CreateSlotCommand("p1", f.Clock.GetUtcNow().AddDays(1), 30, 3));
        var booking = await sender.Send(new BookSlotCommand(slot.Id, "a@x.com", 3));
        Assert.Equal("Confirmed", booking.Status);

        var full = await Assert.ThrowsAsync<DomainException>(() =>
            sender.Send(new BookSlotCommand(slot.Id, "b@x.com", 1)));
        Assert.Equal(ErrorKind.Conflict, full.Kind);

        await sender.Send(new TransitionBookingCommand(booking.Id, "Cancelled", "changed mind", "renter"));
        var list = await sender.Send(new ListSlotsQuery("p1", null, null, null, null));
        Assert.Equal(3, list.Items.Single().SeatsRemaining);

        var history = await sender.Send(new GetBookingHistoryQuery(booking.Id));
        Assert.Equal(new[] { "Confirmed", "Cancelled" }, history.Select(h => h.To));
    }

    [Fact]
    public async Task Unknown_booking_is_not_found()
    {
        using var f = new ApiFactory();
        using var scope = f.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var ex = await Assert.ThrowsAsync<DomainException>(() => sender.Send(new GetBookingHistoryQuery(Guid.NewGuid())));
        Assert.Equal(ErrorKind.NotFound, ex.Kind);
    }
}
