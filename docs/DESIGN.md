# Low-Level Design: Property Showing Booking API

All diagrams are [Mermaid](https://mermaid.js.org/). They render on GitHub, GitLab, and in VS Code
(extension *Markdown Preview Mermaid Support*).

## 1. Component / layer view

```mermaid
flowchart TB
    Client([Client / Swagger UI])

    subgraph API["ASP.NET Core minimal API (Program.cs)"]
        EP["Endpoints<br/>bind input, call ISender, shape HTTP response"]
        EH["ApiExceptionHandler<br/>DomainException -> 400 / 404 / 409"]
    end

    subgraph MED["MediatR"]
        LB["LoggingBehavior<br/>(pipeline, wraps every request)"]
        subgraph H["Handlers (Features/)"]
            H1[CreateSlotHandler]
            H2[ListSlotsHandler]
            H3[BookSlotHandler]
            H4[TransitionBookingHandler]
            H5[GetBookingHistoryHandler]
            H6[ListSlotBookingsHandler]
        end
    end

    subgraph DOM["Domain"]
        BR["BookingRules<br/>pure state machine"]
        M["Slot / Booking / BookingHistoryEntry"]
    end

    subgraph INF["Infrastructure"]
        WL["WriteLock<br/>(per-process, SQLite single writer)"]
        CTX["ShowingDbContext (EF Core)"]
        DB[("SQLite file<br/>showings.db")]
    end

    Client --> EP
    EP -->|"Send(command/query)"| LB --> H
    H3 --> WL
    H4 --> WL
    H4 --> BR
    H --> CTX --> DB
    CTX -.maps.- M
    EP -.exceptions.-> EH
```

## 2. Entity-relationship diagram

```mermaid
erDiagram
    SLOT ||--o{ BOOKING : "has"
    BOOKING ||--|{ BOOKING_HISTORY : "records changes of"

    SLOT {
        guid Id PK
        string PropertyId
        datetime StartsAt "UTC"
        int DurationMinutes "15-120"
        int Capacity "1-20"
        int BookedSeats "CHECK 0 to Capacity"
        datetime CreatedAt
    }
    BOOKING {
        guid Id PK
        guid SlotId FK
        string RenterEmail "lower-cased"
        int PartySize "1-6"
        string Status "Confirmed | Cancelled | Attended | NoShow"
        datetime CreatedAt
    }
    BOOKING_HISTORY {
        int Id PK "auto increment"
        guid BookingId FK
        string FromStatus "null on creation"
        string ToStatus
        datetime At
        string Actor "Owner | Renter"
        string Reason "max 500"
    }
```

Database-level guarantees:

| Constraint | Purpose |
|---|---|
| `CHECK (BookedSeats >= 0 AND BookedSeats <= Capacity)` | Overbooking is impossible even if application code is wrong |
| Unique index `(SlotId, RenterEmail) WHERE Status = 'Confirmed'` | One active booking per renter per slot, but cancelled ones don't block rebooking |
| Index `(PropertyId, StartsAt)` | Fast filtered, ordered listing |

## 3. Class diagram

```mermaid
classDiagram
    direction LR

    class Slot {
        +Guid Id
        +string PropertyId
        +DateTime StartsAt
        +int DurationMinutes
        +int Capacity
        +int BookedSeats
    }
    class Booking {
        +Guid Id
        +Guid SlotId
        +string RenterEmail
        +int PartySize
        +BookingStatus Status
    }
    class BookingHistoryEntry {
        +int Id
        +Guid BookingId
        +BookingStatus? FromStatus
        +BookingStatus ToStatus
        +DateTime At
        +Actor Actor
        +string? Reason
    }
    class BookingRules {
        <<static>>
        +EnsureCanTransition(from, to, actor, slotStartsAt, now)
    }
    class DomainException {
        +ErrorKind Kind
    }

    class IRequest~T~ { <<MediatR>> }
    class IRequestHandler~TReq,TRes~ { <<MediatR>> }

    class CreateSlotCommand
    class ListSlotsQuery
    class BookSlotCommand
    class TransitionBookingCommand
    class GetBookingHistoryQuery
    class ListSlotBookingsQuery

    class CreateSlotHandler
    class ListSlotsHandler
    class BookSlotHandler
    class TransitionBookingHandler
    class GetBookingHistoryHandler
    class ListSlotBookingsHandler

    class ShowingDbContext {
        +DbSet~Slot~ Slots
        +DbSet~Booking~ Bookings
        +DbSet~BookingHistoryEntry~ History
    }
    class WriteLock {
        +AcquireAsync()
    }

    Slot "1" --> "*" Booking
    Booking "1" --> "*" BookingHistoryEntry

    CreateSlotCommand ..|> IRequest~T~
    ListSlotsQuery ..|> IRequest~T~
    BookSlotCommand ..|> IRequest~T~
    TransitionBookingCommand ..|> IRequest~T~
    GetBookingHistoryQuery ..|> IRequest~T~
    ListSlotBookingsQuery ..|> IRequest~T~

    CreateSlotHandler ..|> IRequestHandler~TReq,TRes~
    ListSlotsHandler ..|> IRequestHandler~TReq,TRes~
    BookSlotHandler ..|> IRequestHandler~TReq,TRes~
    TransitionBookingHandler ..|> IRequestHandler~TReq,TRes~
    GetBookingHistoryHandler ..|> IRequestHandler~TReq,TRes~
    ListSlotBookingsHandler ..|> IRequestHandler~TReq,TRes~

    CreateSlotHandler --> ShowingDbContext
    ListSlotsHandler --> ShowingDbContext
    BookSlotHandler --> ShowingDbContext
    BookSlotHandler --> WriteLock
    TransitionBookingHandler --> ShowingDbContext
    TransitionBookingHandler --> WriteLock
    TransitionBookingHandler --> BookingRules
    GetBookingHistoryHandler --> ShowingDbContext
    ListSlotBookingsHandler --> ShowingDbContext
    BookingRules ..> DomainException : throws
```

## 4. Booking state machine

```mermaid
stateDiagram-v2
    [*] --> Confirmed : book slot (seats reserved)
    Confirmed --> Cancelled : renter or owner, only before slot start (seats freed)
    Confirmed --> Attended : owner only, at or after slot start
    Confirmed --> NoShow : owner only, at or after slot start
    Cancelled --> [*]
    Attended --> [*]
    NoShow --> [*]
```

| From | To | Actor | When |
|---|---|---|---|
| Confirmed | Cancelled | owner or renter | `now < slot.StartsAt` |
| Confirmed | Attended | owner | `now >= slot.StartsAt` |
| Confirmed | NoShow | owner | `now >= slot.StartsAt` |
| Cancelled / Attended / NoShow | anything | - | never (final) -> 409 |

## 5. Sequence: book a slot

```mermaid
sequenceDiagram
    autonumber
    actor R as Renter
    participant EP as Endpoint
    participant M as MediatR + LoggingBehavior
    participant H as BookSlotHandler
    participant L as WriteLock
    participant DB as SQLite (EF Core)

    R->>EP: POST /slots/{id}/bookings {email, partySize}
    EP->>M: Send(BookSlotCommand)
    M->>H: Handle()
    H->>H: validate email and partySize (else 400)
    H->>L: AcquireAsync()
    H->>DB: SELECT slot
    alt slot missing
        H-->>R: 404
    else slot already started
        H-->>R: 409
    end
    H->>DB: any Confirmed booking for same slot and email?
    opt duplicate
        H-->>R: 409
    end
    H->>DB: BEGIN
    H->>DB: UPDATE Slots SET BookedSeats = BookedSeats + n<br/>WHERE Id = x AND BookedSeats + n <= Capacity
    alt 0 rows affected
        H-->>R: 409 Not enough seats
    else 1 row affected
        H->>DB: INSERT Booking(Confirmed) + INSERT History(null -> Confirmed)
        H->>DB: COMMIT
        H-->>R: 201 Created
    end
    H->>L: release
```

## 6. Sequence: concurrent bookings for the last seats

```mermaid
sequenceDiagram
    participant A as Request A (2 seats)
    participant B as Request B (2 seats)
    participant DB as Database
    Note over DB: Capacity 3, BookedSeats 1 (2 seats left)

    A->>DB: UPDATE ... SET BookedSeats = BookedSeats + 2 WHERE BookedSeats + 2 <= 3
    B->>DB: UPDATE ... SET BookedSeats = BookedSeats + 2 WHERE BookedSeats + 2 <= 3
    Note over DB: The database runs the two statements one after the other
    DB-->>A: 1 row affected (BookedSeats = 3)
    DB-->>B: 0 rows affected (3 + 2 > 3)
    A-->>A: 201 Created
    B-->>B: 409 Not enough seats
```

The condition and the increment are one atomic statement, so there is no gap between "check" and "update" for a
second request to slip into. This holds with several app instances too. `WriteLock` only smooths SQLite's
single-writer limit inside one process; the `CHECK` constraint is a final backstop.

## 7. Sequence: transition a booking (cancel)

```mermaid
sequenceDiagram
    autonumber
    actor U as Owner or Renter
    participant EP as Endpoint
    participant H as TransitionBookingHandler
    participant BR as BookingRules
    participant DB as SQLite (EF Core)

    U->>EP: POST /bookings/{id}/transitions {to, actor, reason}
    EP->>H: Send(TransitionBookingCommand)
    H->>H: parse to and actor (else 400)
    H->>DB: load booking + slot (else 404)
    H->>BR: EnsureCanTransition(from, to, actor, slot.StartsAt, now)
    alt not allowed
        BR-->>U: 409
    else allowed
        H->>DB: BEGIN
        H->>DB: UPDATE booking.Status, INSERT History(from -> to, actor, reason, now)
        opt to = Cancelled
            H->>DB: UPDATE Slots SET BookedSeats = BookedSeats - partySize
        end
        H->>DB: COMMIT
        H-->>U: 200 OK
    end
```

## 7b. Sequence: owner manages bookings of a slot

```mermaid
sequenceDiagram
    autonumber
    actor O as Owner
    participant API as Endpoints
    participant DB as SQLite

    O->>API: GET /slots/{slotId}/bookings?status=Confirmed
    API->>DB: slot exists? (else 404)
    API->>DB: SELECT bookings WHERE SlotId = x AND Status = Confirmed ORDER BY CreatedAt
    API-->>O: 200 page of bookings (id, renterEmail, partySize, status)
    Note over O: Owner now knows each booking id
    O->>API: POST /bookings/{id}/transitions {to: Attended, actor: owner}
    API-->>O: 200 (or 409 if the slot has not started)
```

## 8. Error mapping

| Situation | Exception | HTTP |
|---|---|---|
| Missing/invalid field, bad paging, unknown `to` or `actor` | `DomainException(Validation)` | 400 |
| Malformed JSON or bad route/query value | `BadHttpRequestException` | 400 |
| Slot or booking not found | `DomainException(NotFound)` | 404 |
| Not enough seats, duplicate active booking, slot started, disallowed transition | `DomainException(Conflict)` | 409 |
| Anything else | unhandled | 500 |

## 9. Design decisions

- **MediatR (v12.4.1):** each use case is a command or query with one handler. Endpoints stay thin. 12.x is
  the last Apache-2.0 line; later versions need a commercial licence for some uses.
- **Pipeline behaviour:** `LoggingBehavior` shows how cross-cutting concerns attach to every request.
- **Pure domain rules:** `BookingRules` has no I/O, so it is unit tested without a database.
- **Time:** injected `TimeProvider`, so tests control "before/after slot start".
- **Seat accounting:** a counter on the slot, updated by a conditional SQL statement.
- **History:** append-only table; the first row is the creation (`from = null`).
