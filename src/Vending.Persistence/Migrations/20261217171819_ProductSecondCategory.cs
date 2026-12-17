using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vending.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductSecondCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SecondCategoryId",
                table: "Products",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Products_SecondCategoryId",
                table: "Products",
                column: "SecondCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_Categories_SecondCategoryId",
                table: "Products",
                column: "SecondCategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Products_Categories_SecondCategoryId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_SecondCategoryId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "SecondCategoryId",
                table: "Products");
        }
    }
}
