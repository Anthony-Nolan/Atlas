using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.SearchTracking.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFailureInfoStage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MatchPrediction_FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequests",
                type: "nvarchar(50)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MatchingAlgorithm_FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequests",
                type: "nvarchar(50)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequestMatchPredictions",
                type: "nvarchar(50)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequestMatchingAlgorithmAttempts",
                type: "nvarchar(50)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MatchPrediction_FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequests");

            migrationBuilder.DropColumn(
                name: "MatchingAlgorithm_FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequests");

            migrationBuilder.DropColumn(
                name: "FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequestMatchPredictions");

            migrationBuilder.DropColumn(
                name: "FailureInfo_Stage",
                schema: "SearchTracking",
                table: "SearchRequestMatchingAlgorithmAttempts");
        }
    }
}
