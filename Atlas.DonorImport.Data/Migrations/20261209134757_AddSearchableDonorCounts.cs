using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.DonorImport.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSearchableDonorCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SearchableDonorCounts",
                schema: "Donors",
                columns: table => new
                {
                    RegistryCode = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    DonorType = table.Column<int>(type: "int", nullable: false),
                    DonorCount = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SearchableDonorCounts", x => new { x.RegistryCode, x.DonorType });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SearchableDonorCounts",
                schema: "Donors");
        }
    }
}
