using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PoEBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OfferListings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    LeagueId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ListingId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ItemName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    BaseType = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    PriceAmount = table.Column<decimal>(type: "TEXT", nullable: true),
                    PriceCurrency = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    GoldFee = table.Column<long>(type: "INTEGER", nullable: true),
                    Seller = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Method = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    IndexedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    StashName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    RawJson = table.Column<string>(type: "TEXT", nullable: false),
                    FirstObservedAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferListings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SearchProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SourceId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    LeagueId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SourceUrl = table.Column<string>(type: "TEXT", nullable: false),
                    QueryJson = table.Column<string>(type: "TEXT", nullable: false),
                    IsInstantBuyoutOnly = table.Column<bool>(type: "INTEGER", nullable: false),
                    PolicyCurrency = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PolicyMaxPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    PolicyMaxGoldFee = table.Column<long>(type: "INTEGER", nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    PollIntervalSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SearchProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DryRunDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferListingId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SearchProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PolicyCurrency = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PolicyMaxPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    PolicyMaxGoldFee = table.Column<long>(type: "INTEGER", nullable: false),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ReasonsJson = table.Column<string>(type: "TEXT", nullable: false),
                    EvaluatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DryRunDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DryRunDecisions_OfferListings_OfferListingId",
                        column: x => x.OfferListingId,
                        principalTable: "OfferListings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DryRunDecisions_SearchProfiles_SearchProfileId",
                        column: x => x.SearchProfileId,
                        principalTable: "SearchProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProfileSeenListings",
                columns: table => new
                {
                    SearchProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ListingId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    IsBaseline = table.Column<bool>(type: "INTEGER", nullable: false),
                    SeenAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileSeenListings", x => new { x.SearchProfileId, x.ListingId });
                    table.ForeignKey(
                        name: "FK_ProfileSeenListings_SearchProfiles_SearchProfileId",
                        column: x => x.SearchProfileId,
                        principalTable: "SearchProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SearchPollingStates",
                columns: table => new
                {
                    SearchProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    BaselineEstablished = table.Column<bool>(type: "INTEGER", nullable: false),
                    BaselineCutoffUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    LastAttemptAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    LastSuccessAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    LastWarning = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    LastNewListings = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SearchPollingStates", x => x.SearchProfileId);
                    table.ForeignKey(
                        name: "FK_SearchPollingStates_SearchProfiles_SearchProfileId",
                        column: x => x.SearchProfileId,
                        principalTable: "SearchProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DryRunDecisions_OfferListingId_SearchProfileId",
                table: "DryRunDecisions",
                columns: new[] { "OfferListingId", "SearchProfileId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DryRunDecisions_SearchProfileId",
                table: "DryRunDecisions",
                column: "SearchProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferListings_OwnerId_FirstObservedAtUtc",
                table: "OfferListings",
                columns: new[] { "OwnerId", "FirstObservedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OfferListings_OwnerId_SourceId_LeagueId_ListingId",
                table: "OfferListings",
                columns: new[] { "OwnerId", "SourceId", "LeagueId", "ListingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SearchProfiles_OwnerId_SourceId_LeagueId",
                table: "SearchProfiles",
                columns: new[] { "OwnerId", "SourceId", "LeagueId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DryRunDecisions");

            migrationBuilder.DropTable(
                name: "ProfileSeenListings");

            migrationBuilder.DropTable(
                name: "SearchPollingStates");

            migrationBuilder.DropTable(
                name: "OfferListings");

            migrationBuilder.DropTable(
                name: "SearchProfiles");
        }
    }
}
