using ArticleReader.Persistence.Articles;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ArticleReader.Persistence.Migrations;

[DbContext(typeof(ArticleDbContext))]
[Migration("202612040001_InitialCreate")]
public sealed class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Articles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OriginalUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                NormalizedUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                Author = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                Description = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                ExtractedContent = table.Column<string>(type: "TEXT", nullable: true),
                FeaturedImageUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                SourceDomain = table.Column<string>(type: "TEXT", maxLength: 253, nullable: false),
                ExtractionStatus = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ExtractionError = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Articles", x => x.Id));

        migrationBuilder.CreateTable(
            name: "ExtractionAttempts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ArticleId = table.Column<Guid>(type: "TEXT", nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ExtractionMethod = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Error = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                Warnings = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ExtractionAttempts", x => x.Id);
                table.ForeignKey("FK_ExtractionAttempts_Articles_ArticleId", x => x.ArticleId, "Articles", "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex("IX_Articles_CreatedAt", "Articles", "CreatedAt");
        migrationBuilder.CreateIndex("IX_Articles_NormalizedUrl", "Articles", "NormalizedUrl", unique: true);
        migrationBuilder.CreateIndex("IX_ExtractionAttempts_ArticleId_StartedAt", "ExtractionAttempts", new[] { "ArticleId", "StartedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("ExtractionAttempts");
        migrationBuilder.DropTable("Articles");
    }
}
