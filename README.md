# Property Showing Booking API (MediatR edition)

.NET 8, ASP.NET Core minimal API, **MediatR**, **EF Core + SQLite**, **Swagger**, xUnit tests.
Full low-level design with diagrams: [docs/DESIGN.md](docs/DESIGN.md).

## Run

```bash
dotnet run --project src/ShowingApi     # note the port printed in the console
# Swagger UI:  http://localhost:<port>/swagger
dotnet test                              # unit + MediatR handler + HTTP integration tests
```

SQLite file `showings.db` is created in the working directory on first start (`EnsureCreated`, no migrations).

## Endpoints

| Method | Path                                           | Success | Errors               |
| ------ | ---------------------------------------------- | ------- | -------------------- |
| POST   | `/slots`                                       | 201     | 400                  |
| GET    | `/slots?propertyId=&from=&to=&page=&pageSize=` | 200     | 400 (pageSize > 100) |
| POST   | `/slots/{id}/bookings`                         | 201     | 400, 404, 409        |
| GET    | `/slots/{id}/bookings?status=&page=&pageSize=` | 200     | 400, 404             |
| POST   | `/bookings/{id}/transitions`                   | 200     | 400, 404, 409        |
| GET    | `/bookings/{id}/history`                       | 200     | 404                  |

Errors are `application/problem+json`.

**Owner view:** `GET /slots/{id}/bookings` is how an owner discovers booking ids (renters only get their own id
when they book). Use those ids with `POST /bookings/{id}/transitions` to mark Attended / NoShow or cancel.
Optional `status` filter (`Confirmed`, `Cancelled`, `Attended`, `NoShow`), ordered by booking time, paged like `/slots`.
**Known limitation:** there is no authentication, so this endpoint exposes renter emails to any caller.
A real system would require an owner login and check the caller owns the property.

## Project layout

```
src/ShowingApi
  Program.cs                      endpoints, DI, MediatR + Swagger setup, error mapping
  Features/Slots/                 CreateSlot, ListSlots        (command/query + handler per file)
  Features/Bookings/              BookSlot, TransitionBooking, GetBookingHistory, ListSlotBookings
  Domain/                         entities, BookingRules (pure state machine), DomainException
  Data/ShowingDbContext.cs        EF mapping, indexes, constraints
  Common/                         DTOs, mapping, validation helpers, WriteLock, LoggingBehavior
tests/ShowingApi.Tests            BookingRulesTests, MediatRHandlerTests, ApiTests, SlotBookingsTests (HTTP + real SQLite)
docs/DESIGN.md                    component, ER, class, state, sequence diagrams
```

## Main design decisions

- **Overbooking is impossible:** booking runs one atomic `UPDATE ... SET BookedSeats = BookedSeats + n WHERE
BookedSeats + n <= Capacity`; 0 rows changed means 409. A `CHECK` constraint backs it up. `WriteLock` only
  avoids SQLite "database is locked" inside one process and is not needed for correctness.
- **One active booking per renter per slot:** partial unique index where `Status = 'Confirmed'`.
- **Transitions:** pure `BookingRules`; cancelling frees seats in the same transaction as the status change and history row.
- **Status codes:** unknown `to`/`actor` = 400; well-formed but disallowed transition = 409.

## What I'd do with more time

- Authentication; derive `actor` from identity and check property ownership.
- EF migrations and a SQL Server (Docker) test run.
- Idempotency keys for booking; `GET /slots/{id}`; a cross-slot owner dashboard (`GET /bookings?propertyId=&status=`).
- Validation as a MediatR pipeline behaviour (e.g. FluentValidation) instead of inside handlers.
- Overlap checks for a property's slots, CI, Dockerfile.
