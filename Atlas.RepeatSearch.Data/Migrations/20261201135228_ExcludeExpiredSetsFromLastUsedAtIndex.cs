using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.RepeatSearch.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExcludeExpiredSetsFromLastUsedAtIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CanonicalResultSets_LastUsedAt",
                schema: "RepeatSearch",
                table: "CanonicalResultSets");

            migrationBuilder.CreateIndex(
                name: "IX_CanonicalResultSets_LastUsedAt",
                schema: "RepeatSearch",
                table: "CanonicalResultSets",
                column: "LastUsedAt",
                filter: "[Status] <> 3")
                .Annotation("SqlServer:Include", new[] { "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CanonicalResultSets_LastUsedAt",
                schema: "RepeatSearch",
                table: "CanonicalResultSets");

            migrationBuilder.CreateIndex(
                name: "IX_CanonicalResultSets_LastUsedAt",
                schema: "RepeatSearch",
                table: "CanonicalResultSets",
                column: "LastUsedAt");
        }
    }
}
