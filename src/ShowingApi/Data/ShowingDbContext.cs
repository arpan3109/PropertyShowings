using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ShowingApi.Domain;

namespace ShowingApi.Data;

public class ShowingDbContext(DbContextOptions<ShowingDbContext> options) : DbContext(options)
{
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<BookingHistoryEntry> History => Set<BookingHistoryEntry>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        // SQLite hands DateTimes back as Kind=Unspecified; force UTC so JSON gets a 'Z'.
        var utc = new ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        mb.Entity<Slot>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PropertyId).HasMaxLength(100).IsRequired();
            e.Property(x => x.StartsAt).HasConversion(utc);
            e.Property(x => x.CreatedAt).HasConversion(utc);
            e.HasIndex(x => new { x.PropertyId, x.StartsAt });
            // Last line of defence for the "never overbooked" invariant.
            e.ToTable(t => t.HasCheckConstraint("CK_Slot_Seats", "BookedSeats >= 0 AND BookedSeats <= Capacity"));
        });

        mb.Entity<Booking>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.RenterEmail).HasMaxLength(254).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CreatedAt).HasConversion(utc);
            e.HasOne(x => x.Slot).WithMany().HasForeignKey(x => x.SlotId);
            // One ACTIVE (Confirmed) booking per renter per slot. Enforced by the database,
            // so it holds even if two requests race past the application-level check.
            e.HasIndex(x => new { x.SlotId, x.RenterEmail })
                .IsUnique()
                .HasFilter("\"Status\" = 'Confirmed'");
        });

        mb.Entity<BookingHistoryEntry>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Actor).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.At).HasConversion(utc);
            e.HasIndex(x => x.BookingId);
        });
    }
}
