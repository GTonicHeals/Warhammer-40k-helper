using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warhammer.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTabletopMap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ControllingOrderId",
                table: "Nodes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KnownControllingOrderId",
                table: "Nodes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KnownControllingPlayerId",
                table: "Nodes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OwnerKnown",
                table: "Nodes",
                type: "INTEGER",
                nullable: true,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Expeditions",
                columns: table => new
                {
                    CampaignId = table.Column<int>(type: "INTEGER", nullable: false),
                    PartyOrderId = table.Column<string>(type: "TEXT", nullable: true),
                    PartyTerritoryId = table.Column<string>(type: "TEXT", nullable: true),
                    TokenPresetId = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "crisis"),
                    TokenImage = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Expeditions", x => x.CampaignId);
                    table.ForeignKey(
                        name: "FK_Expeditions_Campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "Campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            foreach (var sql in TabletopMapBackfill.Sql)
                migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Expeditions");

            migrationBuilder.DropColumn(
                name: "ControllingOrderId",
                table: "Nodes");

            migrationBuilder.DropColumn(
                name: "KnownControllingOrderId",
                table: "Nodes");

            migrationBuilder.DropColumn(
                name: "KnownControllingPlayerId",
                table: "Nodes");

            migrationBuilder.DropColumn(
                name: "OwnerKnown",
                table: "Nodes");
        }
    }
}
