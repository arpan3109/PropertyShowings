using ShowingApi.Domain;
using Xunit;

namespace ShowingApi.Tests;

/// <summary>Pure state-machine tests: no HTTP, no database.</summary>
public class BookingRulesTests
{
    private static readonly DateTime Start = new(2030, 1, 2, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Before = Start.AddHours(-1);
    private static readonly DateTime After = Start.AddMinutes(5);

    private static void Allowed(BookingStatus from, BookingStatus to, Actor actor, DateTime now) =>
        BookingRules.EnsureCanTransition(from, to, actor, Start, now);

    private static void Rejected(BookingStatus from, BookingStatus to, Actor actor, DateTime now)
    {
        var ex = Assert.Throws<DomainException>(() => BookingRules.EnsureCanTransition(from, to, actor, Start, now));
        Assert.Equal(ErrorKind.Conflict, ex.Kind);
    }

    [Theory]
    [InlineData(Actor.Owner)]
    [InlineData(Actor.Renter)]
    public void Cancel_before_start_is_allowed_for_either_actor(Actor actor) =>
        Allowed(BookingStatus.Confirmed, BookingStatus.Cancelled, actor, Before);

    [Theory]
    [InlineData(Actor.Owner)]
    [InlineData(Actor.Renter)]
    public void Cancel_at_or_after_start_is_rejected(Actor actor)
    {
        Rejected(BookingStatus.Confirmed, BookingStatus.Cancelled, actor, Start);
        Rejected(BookingStatus.Confirmed, BookingStatus.Cancelled, actor, After);
    }

    [Theory]
    [InlineData(BookingStatus.Attended)]
    [InlineData(BookingStatus.NoShow)]
    public void Owner_can_mark_attended_or_noshow_after_start(BookingStatus to)
    {
        Allowed(BookingStatus.Confirmed, to, Actor.Owner, Start);
        Allowed(BookingStatus.Confirmed, to, Actor.Owner, After);
    }

    [Theory]
    [InlineData(BookingStatus.Attended)]
    [InlineData(BookingStatus.NoShow)]
    public void Attended_or_noshow_before_start_is_rejected(BookingStatus to) =>
        Rejected(BookingStatus.Confirmed, to, Actor.Owner, Before);

    [Theory]
    [InlineData(BookingStatus.Attended)]
    [InlineData(BookingStatus.NoShow)]
    public void Renter_cannot_mark_attended_or_noshow(BookingStatus to) =>
        Rejected(BookingStatus.Confirmed, to, Actor.Renter, After);

    [Theory]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Attended)]
    [InlineData(BookingStatus.NoShow)]
    public void Final_states_cannot_change(BookingStatus from)
    {
        foreach (var to in Enum.GetValues<BookingStatus>())
            Rejected(from, to, Actor.Owner, After);
    }

    [Fact]
    public void Confirmed_to_Confirmed_is_rejected() =>
        Rejected(BookingStatus.Confirmed, BookingStatus.Confirmed, Actor.Owner, Before);
}
