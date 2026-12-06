using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace ShowingApi.Tests;

public record SlotView(Guid Id, string PropertyId, DateTime StartsAt, int DurationMinutes, int Capacity, int BookedSeats, int SeatsRemaining);
public record PageView(List<SlotView> Items, int Page, int PageSize, int TotalCount);
public record BookingView(Guid Id, Guid SlotId, string RenterEmail, int PartySize, string Status);
public record HistoryView(string? From, string To, DateTime At, string Actor, string? Reason);

/// <summary>End-to-end tests through the HTTP pipeline and a real SQLite database.</summary>
public class ApiTests
{
    // Clock starts at 2030-01-01 09:00Z; slots default to the next day 10:00Z.
    private static readonly DateTimeOffset SlotStart = new(2030, 1, 2, 10, 0, 0, TimeSpan.Zero);

    private static async Task<SlotView> CreateSlot(HttpClient c, string property = "p1", int capacity = 5, DateTimeOffset? start = null)
    {
        var r = await c.PostAsJsonAsync("/slots", new { propertyId = property, startsAt = start ?? SlotStart, durationMinutes = 30, capacity });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<SlotView>())!;
    }

    private static Task<HttpResponseMessage> Book(HttpClient c, Guid slotId, string email, int party) =>
        c.PostAsJsonAsync($"/slots/{slotId}/bookings", new { renterEmail = email, partySize = party });

    private static async Task<BookingView> BookOk(HttpClient c, Guid slotId, string email, int party)
    {
        var r = await Book(c, slotId, email, party);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<BookingView>())!;
    }

    private static Task<HttpResponseMessage> Transition(HttpClient c, Guid bookingId, string to, string actor, string? reason = null) =>
        c.PostAsJsonAsync($"/bookings/{bookingId}/transitions", new { to, actor, reason });

    private static async Task<SlotView> SlotById(HttpClient c, string property, Guid id)
    {
        var page = (await c.GetFromJsonAsync<PageView>($"/slots?propertyId={property}"))!;
        return page.Items.Single(s => s.Id == id);
    }

    // ---------- slot creation / listing ----------

    [Theory]
    [InlineData(14, 5)]
    [InlineData(121, 5)]
    [InlineData(30, 0)]
    [InlineData(30, 21)]
    public async Task Create_slot_rejects_out_of_range_values(int duration, int capacity)
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var r = await c.PostAsJsonAsync("/slots", new { propertyId = "p1", startsAt = SlotStart, durationMinutes = duration, capacity });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Create_slot_rejects_start_in_the_past_and_missing_fields()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var past = await c.PostAsJsonAsync("/slots", new { propertyId = "p1", startsAt = f.Clock.GetUtcNow().AddMinutes(-1), durationMinutes = 30, capacity = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        var empty = await c.PostAsJsonAsync("/slots", new { });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task List_is_filtered_ordered_paged_and_shows_seats_remaining()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var later = await CreateSlot(c, "p1", 4, SlotStart.AddDays(1));
        var earlier = await CreateSlot(c, "p1", 4, SlotStart);
        await CreateSlot(c, "other", 4, SlotStart);
        await BookOk(c, earlier.Id, "a@x.com", 3);

        var page = (await c.GetFromJsonAsync<PageView>("/slots?propertyId=p1"))!;
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(new[] { earlier.Id, later.Id }, page.Items.Select(s => s.Id));
        Assert.Equal(1, page.Items[0].SeatsRemaining);
        Assert.Equal(4, page.Items[1].SeatsRemaining);

        var ranged = (await c.GetFromJsonAsync<PageView>($"/slots?propertyId=p1&from={Uri.EscapeDataString(SlotStart.AddHours(1).ToString("o"))}"))!;
        Assert.Single(ranged.Items);
        Assert.Equal(later.Id, ranged.Items[0].Id);

        var paged = (await c.GetFromJsonAsync<PageView>("/slots?propertyId=p1&page=2&pageSize=1"))!;
        Assert.Equal(later.Id, paged.Items.Single().Id);
        Assert.Equal(2, paged.TotalCount);
    }

    [Theory]
    [InlineData("pageSize=101")]
    [InlineData("pageSize=0")]
    [InlineData("page=0")]
    public async Task List_rejects_bad_paging(string query)
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"/slots?{query}")).StatusCode);
    }

    // ---------- booking rules ----------

    [Theory]
    [InlineData("not-an-email", 2)]
    [InlineData("a@x.com", 0)]
    [InlineData("a@x.com", 7)]
    public async Task Booking_rejects_bad_input(string email, int party)
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        Assert.Equal(HttpStatusCode.BadRequest, (await Book(c, slot.Id, email, party)).StatusCode);
    }

    [Fact]
    public async Task Booking_unknown_slot_is_404()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await Book(c, Guid.NewGuid(), "a@x.com", 1)).StatusCode);
    }

    [Fact]
    public async Task Booking_starts_confirmed_and_uses_seats()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c, capacity: 5);
        var b = await BookOk(c, slot.Id, "A@X.com", 3);
        Assert.Equal("Confirmed", b.Status);
        Assert.Equal("a@x.com", b.RenterEmail); // normalised
        Assert.Equal(2, (await SlotById(c, "p1", slot.Id)).SeatsRemaining);
    }

    [Fact]
    public async Task Booking_more_than_remaining_seats_is_409_and_does_not_change_seats()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c, capacity: 4);
        await BookOk(c, slot.Id, "a@x.com", 3);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(c, slot.Id, "b@x.com", 2)).StatusCode);
        Assert.Equal(1, (await SlotById(c, "p1", slot.Id)).SeatsRemaining);
    }

    [Fact]
    public async Task Same_renter_cannot_hold_two_active_bookings_but_can_rebook_after_cancelling()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        var first = await BookOk(c, slot.Id, "a@x.com", 1);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(c, slot.Id, "A@x.com", 1)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Transition(c, first.Id, "Cancelled", "renter")).StatusCode);
        await BookOk(c, slot.Id, "a@x.com", 1);
    }

    [Fact]
    public async Task Cannot_book_a_slot_that_has_started()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        f.Clock.Set(SlotStart.AddMinutes(1));
        Assert.Equal(HttpStatusCode.Conflict, (await Book(c, slot.Id, "a@x.com", 1)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_bookings_never_overbook_the_slot()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c, capacity: 5);

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => Book(c, slot.Id, $"renter{i}@x.com", 1)));

        Assert.Equal(5, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(15, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var after = await SlotById(c, "p1", slot.Id);
        Assert.Equal(5, after.BookedSeats);
        Assert.Equal(0, after.SeatsRemaining);
    }

    // ---------- transitions ----------

    [Fact]
    public async Task Cancelling_frees_the_seats_and_is_recorded_in_history()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c, capacity: 4);
        var b = await BookOk(c, slot.Id, "a@x.com", 4);
        Assert.Equal(0, (await SlotById(c, "p1", slot.Id)).SeatsRemaining);

        f.Clock.Set(f.Clock.GetUtcNow().AddMinutes(10));
        var r = await Transition(c, b.Id, "Cancelled", "owner", "Property sold");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(4, (await SlotById(c, "p1", slot.Id)).SeatsRemaining);

        var history = (await c.GetFromJsonAsync<List<HistoryView>>($"/bookings/{b.Id}/history"))!;
        Assert.Equal(2, history.Count);
        Assert.Null(history[0].From);
        Assert.Equal("Confirmed", history[0].To);
        Assert.Equal("Confirmed", history[1].From);
        Assert.Equal("Cancelled", history[1].To);
        Assert.Equal("Owner", history[1].Actor);
        Assert.Equal("Property sold", history[1].Reason);
        Assert.Equal(f.Clock.GetUtcNow().UtcDateTime, history[1].At);
    }

    [Fact]
    public async Task Cancel_after_start_is_409()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        var b = await BookOk(c, slot.Id, "a@x.com", 1);
        f.Clock.Set(SlotStart.AddMinutes(1));
        Assert.Equal(HttpStatusCode.Conflict, (await Transition(c, b.Id, "Cancelled", "renter")).StatusCode);
    }

    [Fact]
    public async Task Attended_requires_owner_and_started_slot_then_is_final()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        var b = await BookOk(c, slot.Id, "a@x.com", 1);

        Assert.Equal(HttpStatusCode.Conflict, (await Transition(c, b.Id, "Attended", "owner")).StatusCode); // too early

        f.Clock.Set(SlotStart.AddMinutes(1));
        Assert.Equal(HttpStatusCode.Conflict, (await Transition(c, b.Id, "Attended", "renter")).StatusCode); // wrong actor
        Assert.Equal(HttpStatusCode.OK, (await Transition(c, b.Id, "Attended", "owner")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Transition(c, b.Id, "NoShow", "owner")).StatusCode);    // final
    }

    [Fact]
    public async Task Transition_input_errors_and_missing_booking()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        var b = await BookOk(c, slot.Id, "a@x.com", 1);

        Assert.Equal(HttpStatusCode.BadRequest, (await Transition(c, b.Id, "Exploded", "owner")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Transition(c, b.Id, "Cancelled", "janitor")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Transition(c, Guid.NewGuid(), "Cancelled", "owner")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/bookings/{Guid.NewGuid()}/history")).StatusCode);
    }
}
