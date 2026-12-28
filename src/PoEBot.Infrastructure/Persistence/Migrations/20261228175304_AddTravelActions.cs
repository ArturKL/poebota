using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PoEBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTravelActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TravelActions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferListingId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SearchProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DecisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    QueryJson = table.Column<string>(type: "TEXT", nullable: false),
                    AllowReadOnlyHover = table.Column<bool>(type: "INTEGER", nullable: false),
                    ExpectedSourceId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ExpectedLeagueId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ExpectedListingId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ExpectedItemName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    ExpectedBaseType = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ExpectedPriceAmount = table.Column<decimal>(type: "TEXT", nullable: false),
                    ExpectedPriceCurrency = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ExpectedGoldFee = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpectedSeller = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    ExpectedIndexedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    StopCode = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    TeleportAcceptedBy = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    StartedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    CompletedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    InitialAttemptStartedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    InDemandObservedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    ContinueAttemptStartedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    TeleportAcceptedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TravelActions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InDemandObservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TravelActionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferListingId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ObservedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InDemandObservations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InDemandObservations_TravelActions_TravelActionId",
                        column: x => x.TravelActionId,
                        principalTable: "TravelActions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InDemandObservations_OfferListingId_AccountId_ObservedAtUtc",
                table: "InDemandObservations",
                columns: new[] { "OfferListingId", "AccountId", "ObservedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_InDemandObservations_TravelActionId",
                table: "InDemandObservations",
                column: "TravelActionId");

            migrationBuilder.CreateIndex(
                name: "IX_TravelActions_OfferListingId",
                table: "TravelActions",
                column: "OfferListingId");

            migrationBuilder.CreateIndex(
                name: "IX_TravelActions_OwnerId_AccountId",
                table: "TravelActions",
                columns: new[] { "OwnerId", "AccountId" },
                unique: true,
                filter: "\"IsActive\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_TravelActions_OwnerId_AccountId_Status",
                table: "TravelActions",
                columns: new[] { "OwnerId", "AccountId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_TravelActions_OwnerId_CreatedAtUtc",
                table: "TravelActions",
                columns: new[] { "OwnerId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InDemandObservations");

            migrationBuilder.DropTable(
                name: "TravelActions");
        }
    }
}
