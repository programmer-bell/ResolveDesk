using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveDesk.Domain.Categories;

namespace ResolveDesk.Infrastructure.Persistence.Configurations;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    // Fixed values keep migrations deterministic; HasData compares the model, not the clock.
    private static readonly DateTimeOffset SeededAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");

        builder.HasKey(category => category.Id);

        builder.Property(category => category.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(category => category.Name)
            .HasColumnName("name")
            .HasMaxLength(60)
            .IsRequired();

        builder.HasIndex(category => category.Name)
            .IsUnique();

        builder.Property(category => category.IsActive)
            .HasColumnName("is_active")
            .IsRequired();

        builder.Property(category => category.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasData(
            new Category { Id = Guid.Parse("0190a000-0001-7000-8000-000000000001"), Name = "Hardware", IsActive = true, CreatedAt = SeededAt },
            new Category { Id = Guid.Parse("0190a000-0002-7000-8000-000000000002"), Name = "Software", IsActive = true, CreatedAt = SeededAt },
            new Category { Id = Guid.Parse("0190a000-0003-7000-8000-000000000003"), Name = "Network", IsActive = true, CreatedAt = SeededAt },
            new Category { Id = Guid.Parse("0190a000-0004-7000-8000-000000000004"), Name = "Account", IsActive = true, CreatedAt = SeededAt },
            new Category { Id = Guid.Parse("0190a000-0005-7000-8000-000000000005"), Name = "Other", IsActive = true, CreatedAt = SeededAt });
    }
}
