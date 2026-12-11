using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveDesk.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261211155759_AddTicketEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ticket_events",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                type = table.Column<short>(type: "smallint", nullable: false),
                old_value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                new_value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ticket_events", x => x.id);
                table.ForeignKey(
                    name: "FK_ticket_events_tickets_ticket_id",
                    column: x => x.ticket_id,
                    principalTable: "tickets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ticket_events_users_actor_id",
                    column: x => x.actor_id,
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ticket_events_actor_id",
            table: "ticket_events",
            column: "actor_id");

        migrationBuilder.CreateIndex(
            name: "ix_ticket_events_ticket_id_created_at",
            table: "ticket_events",
            columns: new[] { "ticket_id", "created_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ticket_events");
    }
}
