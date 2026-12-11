using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ResolveDesk.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261211073232_AddCategoriesAndSlaPolicies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "categories",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_categories", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "sla_policies",
            columns: table => new
            {
                priority = table.Column<short>(type: "smallint", nullable: false),
                first_response_minutes = table.Column<int>(type: "integer", nullable: false),
                resolution_minutes = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sla_policies", x => x.priority);
                table.CheckConstraint("ck_sla_policies_first_response_minutes", "first_response_minutes > 0");
                table.CheckConstraint("ck_sla_policies_resolution_minutes", "resolution_minutes > 0");
            });

        migrationBuilder.InsertData(
            table: "categories",
            columns: new[] { "id", "created_at", "is_active", "name" },
            values: new object[,]
            {
                { new Guid("0190a000-0001-7000-8000-000000000001"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Hardware" },
                { new Guid("0190a000-0002-7000-8000-000000000002"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Software" },
                { new Guid("0190a000-0003-7000-8000-000000000003"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Network" },
                { new Guid("0190a000-0004-7000-8000-000000000004"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Account" },
                { new Guid("0190a000-0005-7000-8000-000000000005"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Other" }
            });

        migrationBuilder.InsertData(
            table: "sla_policies",
            columns: new[] { "priority", "first_response_minutes", "resolution_minutes" },
            values: new object[,]
            {
                { (short)1, 60, 480 },
                { (short)2, 240, 1440 },
                { (short)3, 480, 4320 },
                { (short)4, 1440, 7200 }
            });

        migrationBuilder.CreateIndex(
            name: "IX_categories_name",
            table: "categories",
            column: "name",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "categories");

        migrationBuilder.DropTable(
            name: "sla_policies");
    }
}
