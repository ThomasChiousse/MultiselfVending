using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vending.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChannelPresence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPresent",
                table: "Channels",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPresent",
                table: "Channels");
        }
    }
}
