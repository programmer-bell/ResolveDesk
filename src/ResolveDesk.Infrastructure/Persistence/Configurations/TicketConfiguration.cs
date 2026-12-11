using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveDesk.Domain.Categories;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Infrastructure.Persistence.Configurations;

public sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> builder)
    {
        builder.ToTable("tickets", table =>
        {
            table.HasCheckConstraint(
                "ck_tickets_new_has_no_assignee",
                "NOT (status = 0 AND assignee_id IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_tickets_active_status_has_assignee",
                "status = 0 OR status = 5 OR (status IN (1, 2, 3, 4) AND assignee_id IS NOT NULL)");
        });

        builder.HasKey(ticket => ticket.Id);

        builder.Property(ticket => ticket.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(ticket => ticket.Number)
            .HasColumnName("number")
            .HasDefaultValueSql("nextval('ticket_number_seq')")
            .ValueGeneratedOnAdd()
            .IsRequired();

        builder.HasIndex(ticket => ticket.Number)
            .IsUnique();

        builder.Property(ticket => ticket.Title)
            .HasColumnName("title")
            .HasMaxLength(TicketRules.TitleMaxLength)
            .IsRequired();

        builder.Property(ticket => ticket.Description)
            .HasColumnName("description")
            .HasMaxLength(TicketRules.DescriptionMaxLength)
            .IsRequired();

        builder.Property(ticket => ticket.CategoryId)
            .HasColumnName("category_id")
            .IsRequired();

        builder.Property(ticket => ticket.CustomerId)
            .HasColumnName("customer_id")
            .IsRequired();

        builder.Property(ticket => ticket.AssigneeId)
            .HasColumnName("assignee_id");

        builder.Property(ticket => ticket.Priority)
            .HasColumnName("priority")
            .HasConversion<short>()
            .IsRequired();

        builder.Property(ticket => ticket.Status)
            .HasColumnName("status")
            .HasConversion<short>()
            .IsRequired();

        builder.Property(ticket => ticket.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(ticket => ticket.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Property(ticket => ticket.FirstResponseDueAt)
            .HasColumnName("first_response_due_at")
            .IsRequired();

        builder.Property(ticket => ticket.ResolutionDueAt)
            .HasColumnName("resolution_due_at")
            .IsRequired();

        builder.Property(ticket => ticket.FirstRespondedAt)
            .HasColumnName("first_responded_at");

        builder.Property(ticket => ticket.PausedAt)
            .HasColumnName("paused_at");

        builder.Property(ticket => ticket.ResolvedAt)
            .HasColumnName("resolved_at");

        builder.Property(ticket => ticket.ClosedAt)
            .HasColumnName("closed_at");

        builder.Property(ticket => ticket.PausedSeconds)
            .HasColumnName("paused_seconds")
            .HasDefaultValue(0L)
            .IsRequired();

        builder.Property(ticket => ticket.ResponseBreachedAt)
            .HasColumnName("response_breached_at");

        builder.Property(ticket => ticket.ResolutionBreachedAt)
            .HasColumnName("resolution_breached_at");

        // Npgsql maps a uint row version to PostgreSQL's hidden xmin system column.
        builder.Property(ticket => ticket.RowVersion)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .IsRowVersion();

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(ticket => ticket.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(ticket => ticket.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(ticket => ticket.AssigneeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(ticket => new { ticket.CustomerId, ticket.CreatedAt })
            .HasDatabaseName("ix_tickets_customer_id_created_at")
            .IsDescending(false, true);

        builder.HasIndex(ticket => new { ticket.AssigneeId, ticket.Status })
            .HasDatabaseName("ix_tickets_assignee_id_status");

        builder.HasIndex(ticket => new { ticket.Status, ticket.Priority, ticket.CreatedAt })
            .HasDatabaseName("ix_tickets_status_priority_created_at");

        builder.HasIndex(ticket => ticket.ResolutionDueAt)
            .HasDatabaseName("ix_tickets_resolution_due_at_open")
            .HasFilter("resolution_breached_at IS NULL");
    }
}
