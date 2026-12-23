using Microsoft.EntityFrameworkCore;
using Support.Infrastructure.Entities;

namespace Support.Infrastructure.Data;

public class SupportDbContext(DbContextOptions<SupportDbContext> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketHistory> TicketHistory => Set<TicketHistory>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Ticket>(entity =>
        {
            entity.ToTable("Tickets");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.RequesterId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.RequesterName).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).IsRequired();
            entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.AssignedGroup).HasMaxLength(100);
            entity.Property(x => x.Assignee).HasMaxLength(100);
            entity.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();

            entity.HasIndex(x => x.RequesterId);
            entity.HasIndex(x => new { x.Status, x.Priority });
            entity.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<TicketHistory>(entity =>
        {
            entity.ToTable("TicketHistory");
            entity.HasKey(x => x.Id);

            entity.Property(x => x.EventType).HasMaxLength(60).IsRequired();
            entity.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.AssignedGroup).HasMaxLength(100);
            entity.Property(x => x.Assignee).HasMaxLength(100);
            entity.Property(x => x.Actor).HasMaxLength(120).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.OccurredAt).IsRequired();

            entity.HasOne(x => x.Ticket)
                .WithMany(t => t.History)
                .HasForeignKey(x => x.TicketId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.TicketId, x.OccurredAt });
        });

        modelBuilder.Entity<ProcessedEvent>(entity =>
        {
            entity.ToTable("ProcessedEvents");
            entity.HasKey(x => new { x.EventId, x.ConsumerName });

            entity.Property(x => x.ConsumerName).HasMaxLength(100).IsRequired();
            entity.Property(x => x.EventType).HasMaxLength(60).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ProcessedAt).IsRequired();

            entity.HasIndex(x => x.ProcessedAt);
        });
    }
}
