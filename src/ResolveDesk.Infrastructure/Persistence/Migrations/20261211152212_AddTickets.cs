using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveDesk.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261211152212_AddTickets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateSequence(
            name: "ticket_number_seq",
            startValue: 1001L);

        migrationBuilder.CreateTable(
            name: "tickets",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                number = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "nextval('ticket_number_seq')"),
                title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                description = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                category_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                assignee_id = table.Column<Guid>(type: "uuid", nullable: true),
                priority = table.Column<short>(type: "smallint", nullable: false),
                status = table.Column<short>(type: "smallint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                first_response_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                resolution_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                first_responded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                paused_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                paused_seconds = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                response_breached_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resolution_breached_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_tickets", x => x.id);
                table.CheckConstraint("ck_tickets_active_status_has_assignee", "status = 0 OR status = 5 OR (status IN (1, 2, 3, 4) AND assignee_id IS NOT NULL)");
                table.CheckConstraint("ck_tickets_new_has_no_assignee", "NOT (status = 0 AND assignee_id IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_tickets_categories_category_id",
                    column: x => x.category_id,
                    principalTable: "categories",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_tickets_users_assignee_id",
                    column: x => x.assignee_id,
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_tickets_users_customer_id",
                    column: x => x.customer_id,
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_tickets_assignee_id_status",
            table: "tickets",
            columns: new[] { "assignee_id", "status" });

        migrationBuilder.CreateIndex(
            name: "IX_tickets_category_id",
            table: "tickets",
            column: "category_id");

        migrationBuilder.CreateIndex(
            name: "ix_tickets_customer_id_created_at",
            table: "tickets",
            columns: new[] { "customer_id", "created_at" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "IX_tickets_number",
            table: "tickets",
            column: "number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_tickets_resolution_due_at_open",
            table: "tickets",
            column: "resolution_due_at",
            filter: "resolution_breached_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_tickets_status_priority_created_at",
            table: "tickets",
            columns: new[] { "status", "priority", "created_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "tickets");

        migrationBuilder.DropSequence(
            name: "ticket_number_seq");
    }
}
