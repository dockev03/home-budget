using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBudget.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeferredCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CardCutoffDay",
                table: "Accounts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CardDebitDay",
                table: "Accounts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DebitAccountId",
                table: "Accounts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CardStatements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CycleEnd = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    DebitDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Amount = table.Column<long>(type: "INTEGER", nullable: false),
                    TransferId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardStatements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CardStatements_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_DebitAccountId",
                table: "Accounts",
                column: "DebitAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_CardStatements_AccountId_CycleEnd",
                table: "CardStatements",
                columns: new[] { "AccountId", "CycleEnd" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Accounts_Accounts_DebitAccountId",
                table: "Accounts",
                column: "DebitAccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Accounts_Accounts_DebitAccountId",
                table: "Accounts");

            migrationBuilder.DropTable(
                name: "CardStatements");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_DebitAccountId",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "CardCutoffDay",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "CardDebitDay",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "DebitAccountId",
                table: "Accounts");
        }
    }
}
