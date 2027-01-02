using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CalmNews.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EventPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "has_tiny_images",
                table: "sources",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "image_url",
                table: "articles",
                type: "text",
                nullable: true);

            // Startup never changes a source it already has.
            migrationBuilder.Sql("""
                UPDATE sources SET has_tiny_images = true
                WHERE feed_url IN ('https://www.irozhlas.cz/rss/irozhlas', 'https://feeds.bbci.co.uk/news/world/rss.xml')
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "has_tiny_images",
                table: "sources");

            migrationBuilder.DropColumn(
                name: "image_url",
                table: "articles");
        }
    }
}
