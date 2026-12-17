using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LetsSnipe.Data.Migrations;

public partial class AddGuildIds : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "GuildId",
            schema: "letssnipe",
            table: "Claims",
            type: "decimal(20,0)",
            nullable: false,
            defaultValue: 0m
        );

        migrationBuilder.AddColumn<decimal>(
            name: "GuildId",
            schema: "letssnipe",
            table: "Activities",
            type: "decimal(20,0)",
            nullable: false,
            defaultValue: 0m
        );

        // A Linked Row Names Its Server
        foreach (var table in new[] { "Claims", "Activities" })
        {
            migrationBuilder.Sql(
                $"""
                UPDATE letssnipe.{table}
                SET GuildId = COALESCE(TRY_CONVERT(decimal(20, 0),
                    SUBSTRING(Link, 30, CHARINDEX('/', Link + '/', 30) - 30)), 0)
                WHERE Link LIKE 'https://discord.com/channels/[0-9]%/%';
                """
            );
        }

        // Older Claims Share A Channel With A Linked One
        migrationBuilder.Sql(
            """
            UPDATE claim
            SET GuildId = known.GuildId
            FROM letssnipe.Claims AS claim
            JOIN (
                SELECT ChannelId, MAX(GuildId) AS GuildId
                FROM letssnipe.Claims
                GROUP BY ChannelId
            ) AS known ON known.ChannelId = claim.ChannelId
            WHERE claim.GuildId = 0;
            """
        );

        // Older Rows May Name Their Server
        foreach (var table in new[] { "Claims", "Activities" })
        {
            migrationBuilder.Sql(
                $"""
                UPDATE unknown
                SET GuildId = known.GuildId
                FROM letssnipe.{table} AS unknown
                JOIN (
                    SELECT ServerName, MAX(GuildId) AS GuildId
                    FROM (
                        SELECT ServerName, GuildId FROM letssnipe.Claims
                        UNION ALL
                        SELECT ServerName, GuildId FROM letssnipe.Activities
                    ) AS named
                    GROUP BY ServerName
                ) AS known ON known.ServerName = unknown.ServerName
                WHERE unknown.GuildId = 0;
                """
            );
        }

        // The Rest Belongs To The Linked Row Nearest In Time
        migrationBuilder.Sql(
            """
            UPDATE activity
            SET GuildId = nearest.GuildId
            FROM letssnipe.Activities AS activity
            CROSS APPLY (
                SELECT TOP 1 GuildId
                FROM (
                    SELECT * FROM (
                        SELECT TOP 1 GuildId, OccurredAt
                        FROM letssnipe.Activities
                        WHERE Link IS NOT NULL AND GuildId <> 0
                            AND OccurredAt <= activity.OccurredAt
                        ORDER BY OccurredAt DESC
                    ) AS earlier
                    UNION ALL
                    SELECT * FROM (
                        SELECT TOP 1 GuildId, OccurredAt
                        FROM letssnipe.Activities
                        WHERE Link IS NOT NULL AND GuildId <> 0
                            AND OccurredAt > activity.OccurredAt
                        ORDER BY OccurredAt
                    ) AS later
                ) AS linked
                ORDER BY ABS(DATEDIFF_BIG(second, linked.OccurredAt, activity.OccurredAt))
            ) AS nearest
            WHERE activity.GuildId = 0;
            """
        );

        migrationBuilder.DropIndex(
            name: "IX_Claims_ClaimedAt",
            schema: "letssnipe",
            table: "Claims"
        );

        migrationBuilder.DropIndex(
            name: "IX_Activities_OccurredAt",
            schema: "letssnipe",
            table: "Activities"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Claims_GuildId_ClaimedAt",
            schema: "letssnipe",
            table: "Claims",
            columns: ["GuildId", "ClaimedAt"]
        );

        migrationBuilder.CreateIndex(
            name: "IX_Activities_GuildId_OccurredAt",
            schema: "letssnipe",
            table: "Activities",
            columns: ["GuildId", "OccurredAt"]
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Claims_GuildId_ClaimedAt",
            schema: "letssnipe",
            table: "Claims"
        );

        migrationBuilder.DropIndex(
            name: "IX_Activities_GuildId_OccurredAt",
            schema: "letssnipe",
            table: "Activities"
        );

        migrationBuilder.DropColumn(name: "GuildId", schema: "letssnipe", table: "Claims");

        migrationBuilder.DropColumn(name: "GuildId", schema: "letssnipe", table: "Activities");

        migrationBuilder.CreateIndex(
            name: "IX_Claims_ClaimedAt",
            schema: "letssnipe",
            table: "Claims",
            column: "ClaimedAt"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Activities_OccurredAt",
            schema: "letssnipe",
            table: "Activities",
            column: "OccurredAt"
        );
    }
}
