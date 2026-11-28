using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vending.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveChannelCapacity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Capacity",
                table: "Channels");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Capacity",
                table: "Channels",
                type: "int",
                nullable: true);
        }
    }
}
