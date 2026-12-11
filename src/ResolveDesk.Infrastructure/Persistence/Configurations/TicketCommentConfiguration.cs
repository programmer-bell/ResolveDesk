using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Infrastructure.Persistence.Configurations;

public sealed class TicketCommentConfiguration : IEntityTypeConfiguration<TicketComment>
{
    public void Configure(EntityTypeBuilder<TicketComment> builder)
    {
        builder.ToTable("ticket_comments");

        builder.HasKey(comment => comment.Id);
        builder.Property(comment => comment.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(comment => comment.TicketId)
            .HasColumnName("ticket_id")
            .IsRequired();

        builder.Property(comment => comment.AuthorId)
            .HasColumnName("author_id")
            .IsRequired();

        builder.Property(comment => comment.Body)
            .HasColumnName("body")
            .HasMaxLength(5000)
            .IsRequired();

        builder.Property(comment => comment.IsInternal)
            .HasColumnName("is_internal")
            .IsRequired();

        builder.Property(comment => comment.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasOne<Ticket>()
            .WithMany()
            .HasForeignKey(comment => comment.TicketId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(comment => comment.AuthorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(comment => new { comment.TicketId, comment.CreatedAt })
            .HasDatabaseName("ix_ticket_comments_ticket_id_created_at");
    }
}
