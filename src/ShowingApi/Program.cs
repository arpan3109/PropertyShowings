using System.Text.Json.Serialization;
using MediatR;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using ShowingApi.Common;
using ShowingApi.Data;
using ShowingApi.Domain;
using ShowingApi.Features.Bookings;
using ShowingApi.Features.Slots;

var builder = WebApplication.CreateBuilder(args);

// Connection string is resolved lazily so tests can override it via configuration.
builder.Services.AddDbContext<ShowingDbContext>((sp, o) =>
    o.UseSqlite(sp.GetRequiredService<IConfiguration>().GetConnectionString("Showings") ?? "Data Source=showings.db"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<WriteLock>();

// MediatR: finds every IRequestHandler in this assembly. LoggingBehavior wraps every request.
builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssemblyContaining<Program>();
    cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
});

builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.UseExceptionHandler();
app.UseSwagger();     // /swagger/v1/swagger.json
app.UseSwaggerUI();   // /swagger

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShowingDbContext>();
    db.Database.EnsureCreated();                            // no migrations for a take-home; see README
    db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");  // readers don't block the single writer
}

// Endpoints are thin: bind input -> send a MediatR request -> shape the HTTP response.
app.MapPost("/slots", async (CreateSlotCommand cmd, ISender sender, CancellationToken ct) =>
{
    var slot = await sender.Send(cmd, ct);
    return Results.Created($"/slots/{slot.Id}", slot);
})
.WithTags("Slots").WithSummary("Owner creates a showing slot")
.Produces<SlotDto>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status400BadRequest);

app.MapGet("/slots", async (string? propertyId, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize,
    ISender sender, CancellationToken ct) =>
    Results.Ok(await sender.Send(new ListSlotsQuery(propertyId, from, to, page, pageSize), ct)))
.WithTags("Slots").WithSummary("List slots (filtered, ordered by start, paged, with seats remaining)")
.Produces<PagedResult<SlotDto>>().ProducesProblem(StatusCodes.Status400BadRequest);

app.MapGet("/slots/{id:guid}/bookings", async (Guid id, string? status, int? page, int? pageSize,
    ISender sender, CancellationToken ct) =>
    Results.Ok(await sender.Send(new ListSlotBookingsQuery(id, status, page, pageSize), ct)))
.WithTags("Bookings").WithSummary("Owner view: list the bookings of a slot (gives the booking ids). No auth in this take-home.")
.Produces<PagedResult<BookingDto>>()
.ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound);

app.MapPost("/slots/{id:guid}/bookings", async (Guid id, BookSlotRequest body, ISender sender, CancellationToken ct) =>
{
    var booking = await sender.Send(new BookSlotCommand(id, body.RenterEmail, body.PartySize), ct);
    return Results.Created($"/bookings/{booking.Id}", booking);
})
.WithTags("Bookings").WithSummary("Renter books seats on a slot")
.Produces<BookingDto>(StatusCodes.Status201Created)
.ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

app.MapPost("/bookings/{id:guid}/transitions", async (Guid id, TransitionRequest body, ISender sender, CancellationToken ct) =>
    Results.Ok(await sender.Send(new TransitionBookingCommand(id, body.To, body.Reason, body.Actor), ct)))
.WithTags("Bookings").WithSummary("Cancel, or mark Attended / NoShow")
.Produces<BookingDto>()
.ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

app.MapGet("/bookings/{id:guid}/history", async (Guid id, ISender sender, CancellationToken ct) =>
    Results.Ok(await sender.Send(new GetBookingHistoryQuery(id), ct)))
.WithTags("Bookings").WithSummary("Every state change of a booking")
.Produces<IReadOnlyList<HistoryDto>>().ProducesProblem(StatusCodes.Status404NotFound);

app.Run();

/// <summary>Maps domain failures to 400/404/409 problem+json responses.</summary>
public sealed class ApiExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var (status, title) = ex switch
        {
            DomainException { Kind: ErrorKind.Validation } => (400, "Invalid request"),
            DomainException { Kind: ErrorKind.NotFound } => (404, "Not found"),
            DomainException { Kind: ErrorKind.Conflict } => (409, "Conflict"),
            BadHttpRequestException b => (b.StatusCode, "Invalid request"),
            _ => (0, ""),
        };
        if (status == 0) return false; // anything else -> default 500 handling

        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(
            new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = status, Title = title, Detail = ex.Message }, ct);
        return true;
    }
}

public partial class Program; // lets WebApplicationFactory<Program> see the entry point
