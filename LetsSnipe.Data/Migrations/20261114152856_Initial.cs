using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LetsSnipe.Data.Migrations;

public partial class Initial : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "letssnipe");

        migrationBuilder.CreateTable(
            name: "Activities",
            schema: "letssnipe",
            columns: table => new
            {
                Id = table
                    .Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Kind = table.Column<int>(type: "int", nullable: false),
                ServerName = table.Column<string>(
                    type: "nvarchar(100)",
                    maxLength: 100,
                    nullable: true
                ),
                Text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Activities", x => x.Id);
            }
        );

        migrationBuilder.CreateTable(
            name: "Claims",
            schema: "letssnipe",
            columns: table => new
            {
                Id = table
                    .Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ChannelId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                ServerName = table.Column<string>(
                    type: "nvarchar(100)",
                    maxLength: 100,
                    nullable: true
                ),
                CharacterName = table.Column<string>(
                    type: "nvarchar(200)",
                    maxLength: 200,
                    nullable: false
                ),
                Series = table.Column<string>(
                    type: "nvarchar(300)",
                    maxLength: 300,
                    nullable: true
                ),
                KakeraValue = table.Column<int>(type: "int", nullable: false),
                Reason = table.Column<int>(type: "int", nullable: false),
                IsWished = table.Column<bool>(type: "bit", nullable: false),
                ClaimedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                DivorcedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                DivorceKakera = table.Column<int>(type: "int", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Claims", x => x.Id);
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_Activities_OccurredAt",
            schema: "letssnipe",
            table: "Activities",
            column: "OccurredAt"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Claims_ClaimedAt",
            schema: "letssnipe",
            table: "Claims",
            column: "ClaimedAt"
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Activities", schema: "letssnipe");

        migrationBuilder.DropTable(name: "Claims", schema: "letssnipe");
    }
}
