using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace ShowingApi.Tests;

public record BookingPageView(List<BookingView> Items, int Page, int PageSize, int TotalCount);

/// <summary>Owner view: GET /slots/{id}/bookings.</summary>
public class SlotBookingsTests
{
    private static readonly DateTimeOffset SlotStart = new(2030, 1, 2, 10, 0, 0, TimeSpan.Zero);

    private static async Task<SlotView> CreateSlot(HttpClient c, int capacity = 10)
    {
        var r = await c.PostAsJsonAsync("/slots", new { propertyId = "p1", startsAt = SlotStart, durationMinutes = 30, capacity });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<SlotView>())!;
    }

    private static async Task<BookingView> Book(HttpClient c, Guid slotId, string email, int party = 1)
    {
        var r = await c.PostAsJsonAsync($"/slots/{slotId}/bookings", new { renterEmail = email, partySize = party });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<BookingView>())!;
    }

    [Fact]
    public async Task Owner_can_list_bookings_of_a_slot_with_ids_in_booking_order()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        var first = await Book(c, slot.Id, "a@x.com", 2);
        f.Clock.Set(f.Clock.GetUtcNow().AddMinutes(1));
        var second = await Book(c, slot.Id, "b@x.com", 3);

        var page = (await c.GetFromJsonAsync<BookingPageView>($"/slots/{slot.Id}/bookings"))!;

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(new[] { first.Id, second.Id }, page.Items.Select(b => b.Id));
        Assert.Equal("a@x.com", page.Items[0].RenterEmail);
        Assert.Equal(3, page.Items[1].PartySize);
    }

    [Fact]
    public async Task Status_filter_only_returns_matching_bookings()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        var a = await Book(c, slot.Id, "a@x.com");
        await Book(c, slot.Id, "b@x.com");
        await c.PostAsJsonAsync($"/bookings/{a.Id}/transitions", new { to = "Cancelled", actor = "renter" });

        var confirmed = (await c.GetFromJsonAsync<BookingPageView>($"/slots/{slot.Id}/bookings?status=Confirmed"))!;
        var cancelled = (await c.GetFromJsonAsync<BookingPageView>($"/slots/{slot.Id}/bookings?status=cancelled"))!;

        Assert.Single(confirmed.Items);
        Assert.Equal("b@x.com", confirmed.Items[0].RenterEmail);
        Assert.Single(cancelled.Items);
        Assert.Equal(a.Id, cancelled.Items[0].Id);
    }

    [Fact]
    public async Task Paging_splits_the_list()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        for (var i = 0; i < 3; i++)
        {
            f.Clock.Set(f.Clock.GetUtcNow().AddMinutes(1));
            await Book(c, slot.Id, $"r{i}@x.com");
        }

        var p2 = (await c.GetFromJsonAsync<BookingPageView>($"/slots/{slot.Id}/bookings?page=2&pageSize=2"))!;
        Assert.Equal(3, p2.TotalCount);
        Assert.Single(p2.Items);
        Assert.Equal("r2@x.com", p2.Items[0].RenterEmail);
    }

    [Fact]
    public async Task Owner_flow_list_then_mark_attended_after_start()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        await Book(c, slot.Id, "a@x.com");

        // the owner never saw the booking id: discover it through the list
        var listed = (await c.GetFromJsonAsync<BookingPageView>($"/slots/{slot.Id}/bookings"))!.Items.Single();

        f.Clock.Set(SlotStart.AddMinutes(1));
        var r = await c.PostAsJsonAsync($"/bookings/{listed.Id}/transitions", new { to = "Attended", actor = "owner" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var attended = (await c.GetFromJsonAsync<BookingPageView>($"/slots/{slot.Id}/bookings?status=Attended"))!;
        Assert.Single(attended.Items);
    }

    [Fact]
    public async Task Unknown_slot_is_404()
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/slots/{Guid.NewGuid()}/bookings")).StatusCode);
    }

    [Theory]
    [InlineData("status=Exploded")]
    [InlineData("pageSize=101")]
    [InlineData("page=0")]
    public async Task Bad_query_is_400(string query)
    {
        using var f = new ApiFactory(); var c = f.CreateClient();
        var slot = await CreateSlot(c);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"/slots/{slot.Id}/bookings?{query}")).StatusCode);
    }
}
