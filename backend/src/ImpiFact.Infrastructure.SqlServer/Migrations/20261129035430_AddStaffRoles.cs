using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ImpiFact.Infrastructure.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "roles",
                columns: new[] { "id", "name" },
                values: new object[,]
                {
                    { new Guid("0193a000-0000-7000-8000-000000000006"), "admin" },
                    { new Guid("0193a000-0000-7000-8000-000000000007"), "accountant" },
                    { new Guid("0193a000-0000-7000-8000-000000000008"), "billing_assistant" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "roles",
                keyColumn: "id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000006"));

            migrationBuilder.DeleteData(
                table: "roles",
                keyColumn: "id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000007"));

            migrationBuilder.DeleteData(
                table: "roles",
                keyColumn: "id",
                keyValue: new Guid("0193a000-0000-7000-8000-000000000008"));
        }
    }
}
