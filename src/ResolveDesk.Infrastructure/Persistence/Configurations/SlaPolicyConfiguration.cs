using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;

namespace ResolveDesk.Infrastructure.Persistence.Configurations;

public sealed class SlaPolicyConfiguration : IEntityTypeConfiguration<SlaPolicy>
{
    public void Configure(EntityTypeBuilder<SlaPolicy> builder)
    {
        builder.ToTable("sla_policies", table =>
        {
            table.HasCheckConstraint("ck_sla_policies_first_response_minutes", "first_response_minutes > 0");
            table.HasCheckConstraint("ck_sla_policies_resolution_minutes", "resolution_minutes > 0");
        });

        builder.HasKey(policy => policy.Priority);

        // Enums are stored as smallint (see docs/DATABASE.md).
        builder.Property(policy => policy.Priority)
            .HasColumnName("priority")
            .HasConversion<short>()
            .ValueGeneratedNever();

        builder.Property(policy => policy.FirstResponseMinutes)
            .HasColumnName("first_response_minutes")
            .IsRequired();

        builder.Property(policy => policy.ResolutionMinutes)
            .HasColumnName("resolution_minutes")
            .IsRequired();

        // Targets from docs/FEATURES.md section 5.
        builder.HasData(
            new SlaPolicy { Priority = Priority.Urgent, FirstResponseMinutes = 60, ResolutionMinutes = 480 },
            new SlaPolicy { Priority = Priority.High, FirstResponseMinutes = 240, ResolutionMinutes = 1440 },
            new SlaPolicy { Priority = Priority.Normal, FirstResponseMinutes = 480, ResolutionMinutes = 4320 },
            new SlaPolicy { Priority = Priority.Low, FirstResponseMinutes = 1440, ResolutionMinutes = 7200 });
    }
}
