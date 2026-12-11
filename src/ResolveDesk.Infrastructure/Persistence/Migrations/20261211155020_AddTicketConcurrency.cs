using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveDesk.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261211155020_AddTicketConcurrency : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // xmin is a PostgreSQL system column; it is never created or dropped.
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
