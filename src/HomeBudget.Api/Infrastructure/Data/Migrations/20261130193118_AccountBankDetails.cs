using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBudget.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountBankDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "TransactionId",
                table: "Attachments",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                table: "Attachments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAddress",
                table: "Accounts",
                type: "TEXT",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankHolderName",
                table: "Accounts",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankName",
                table: "Accounts",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Bic",
                table: "Accounts",
                type: "TEXT",
                maxLength: 11,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Iban",
                table: "Accounts",
                type: "TEXT",
                maxLength: 34,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccountLogos",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Content = table.Column<byte[]>(type: "BLOB", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountLogos", x => x.AccountId);
                    table.ForeignKey(
                        name: "FK_AccountLogos_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_AccountId",
                table: "Attachments",
                column: "AccountId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Attachments_Owner",
                table: "Attachments",
                sql: "(\"TransactionId\" IS NULL) <> (\"AccountId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Attachments_Accounts_AccountId",
                table: "Attachments",
                column: "AccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Les documents des comptes n'ont pas d'opération : ils ne survivent pas au retour en arrière.
            migrationBuilder.Sql("DELETE FROM \"Attachments\" WHERE \"TransactionId\" IS NULL;");

            migrationBuilder.DropForeignKey(
                name: "FK_Attachments_Accounts_AccountId",
                table: "Attachments");

            migrationBuilder.DropTable(
                name: "AccountLogos");

            migrationBuilder.DropIndex(
                name: "IX_Attachments_AccountId",
                table: "Attachments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Attachments_Owner",
                table: "Attachments");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "Attachments");

            migrationBuilder.DropColumn(
                name: "BankAddress",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "BankHolderName",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "BankName",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "Bic",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "Iban",
                table: "Accounts");

            migrationBuilder.AlterColumn<Guid>(
                name: "TransactionId",
                table: "Attachments",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);
        }
    }
}
