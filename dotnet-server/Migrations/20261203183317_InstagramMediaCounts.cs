using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace dotnet_server.Migrations
{
    /// <inheritdoc />
    public partial class InstagramMediaCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LikeCount",
                table: "InstagramMedia",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ViewCount",
                table: "InstagramMedia",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LikeCount",
                table: "InstagramMedia");

            migrationBuilder.DropColumn(
                name: "ViewCount",
                table: "InstagramMedia");
        }
    }
}
