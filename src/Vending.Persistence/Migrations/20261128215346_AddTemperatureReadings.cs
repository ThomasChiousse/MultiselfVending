using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vending.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTemperatureReadings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TemperatureReadings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Machine = table.Column<int>(type: "int", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Temperature = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true),
                    Setpoint = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true),
                    CoolUnitOn = table.Column<bool>(type: "bit", nullable: true),
                    DoorOpen = table.Column<bool>(type: "bit", nullable: false),
                    Synced = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TemperatureReadings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TemperatureReadings_Machine_At",
                table: "TemperatureReadings",
                columns: new[] { "Machine", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_TemperatureReadings_Synced",
                table: "TemperatureReadings",
                column: "Synced");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TemperatureReadings");
        }
    }
}
