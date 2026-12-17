using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LetsSnipe.Data.Migrations;

public partial class AddLinks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Link",
            schema: "letssnipe",
            table: "Claims",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true
        );

        migrationBuilder.AddColumn<string>(
            name: "Link",
            schema: "letssnipe",
            table: "Activities",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Link", schema: "letssnipe", table: "Claims");

        migrationBuilder.DropColumn(name: "Link", schema: "letssnipe", table: "Activities");
    }
}
