using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBudget.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PaymentMethods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CheckNumber",
                table: "Transactions",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentMethod",
                table: "Transactions",
                type: "TEXT",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentMethod",
                table: "Recurrences",
                type: "TEXT",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UncashedCheckDays",
                table: "NotificationPreferences",
                type: "INTEGER",
                nullable: false,
                // Préférences existantes : alerte au bout de 30 jours, comme pour un nouvel utilisateur.
                defaultValue: 30);

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_AccountId_CheckNumber",
                table: "Transactions",
                columns: new[] { "AccountId", "CheckNumber" },
                filter: "\"CheckNumber\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_AccountId_CheckNumber",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CheckNumber",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                table: "Recurrences");

            migrationBuilder.DropColumn(
                name: "UncashedCheckDays",
                table: "NotificationPreferences");
        }
    }
}
