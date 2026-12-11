using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Infrastructure.Persistence.Configurations;

public sealed class TicketEventConfiguration : IEntityTypeConfiguration<TicketEvent>
{
    public void Configure(EntityTypeBuilder<TicketEvent> builder)
    {
        builder.ToTable("ticket_events");

        builder.HasKey(ticketEvent => ticketEvent.Id);
        builder.Property(ticketEvent => ticketEvent.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(ticketEvent => ticketEvent.TicketId)
            .HasColumnName("ticket_id")
            .IsRequired();

        builder.Property(ticketEvent => ticketEvent.ActorId)
            .HasColumnName("actor_id");

        builder.Property(ticketEvent => ticketEvent.Type)
            .HasColumnName("type")
            .HasConversion<short>()
            .IsRequired();

        builder.Property(ticketEvent => ticketEvent.OldValue)
            .HasColumnName("old_value")
            .HasMaxLength(200);

        builder.Property(ticketEvent => ticketEvent.NewValue)
            .HasColumnName("new_value")
            .HasMaxLength(200);

        builder.Property(ticketEvent => ticketEvent.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasOne<Ticket>()
            .WithMany()
            .HasForeignKey(ticketEvent => ticketEvent.TicketId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(ticketEvent => ticketEvent.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(ticketEvent => new { ticketEvent.TicketId, ticketEvent.CreatedAt })
            .HasDatabaseName("ix_ticket_events_ticket_id_created_at");
    }
}
