using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBudget.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class LoanContract : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "EffectiveRate",
                table: "Loans",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Fees",
                table: "Loans",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "Lender",
                table: "Loans",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaymentAccountId",
                table: "Loans",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Purpose",
                table: "Loans",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecurrenceId",
                table: "Loans",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reference",
                table: "Loans",
                type: "TEXT",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Loans_PaymentAccountId",
                table: "Loans",
                column: "PaymentAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_RecurrenceId",
                table: "Loans",
                column: "RecurrenceId");

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_Accounts_PaymentAccountId",
                table: "Loans",
                column: "PaymentAccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_Recurrences_RecurrenceId",
                table: "Loans",
                column: "RecurrenceId",
                principalTable: "Recurrences",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Loans_Accounts_PaymentAccountId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_Recurrences_RecurrenceId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_Loans_PaymentAccountId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_Loans_RecurrenceId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "EffectiveRate",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "Fees",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "Lender",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "PaymentAccountId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "Purpose",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "RecurrenceId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "Reference",
                table: "Loans");
        }
    }
}
