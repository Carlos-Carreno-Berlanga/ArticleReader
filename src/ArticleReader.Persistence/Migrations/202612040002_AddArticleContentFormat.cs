using ArticleReader.Persistence.Articles;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ArticleReader.Persistence.Migrations;

[DbContext(typeof(ArticleDbContext))]
[Migration("202612040002_AddArticleContentFormat")]
public sealed class AddArticleContentFormat : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "ContentFormat", table: "Articles", type: "TEXT", maxLength: 32,
            nullable: false, defaultValue: "PlainText");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "ContentFormat", table: "Articles");
}
