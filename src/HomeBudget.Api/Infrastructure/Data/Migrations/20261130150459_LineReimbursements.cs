using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBudget.Api.Infrastructure.Data.Migrations
{
    /// <summary>
    /// Lien de remboursement par ligne (B11) : un virement de la CPAM ou de la mutuelle peut couvrir plusieurs dépenses.
    /// Le lien de l'opération est recopié sur toutes ses lignes, sans perte : le montant remboursé reste la somme des
    /// lignes. La colonne de l'opération est conservée, tenue à jour, pour permettre un retour à la version précédente.
    /// </summary>
    public partial class LineReimbursements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ReimbursesId",
                table: "TransactionLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransactionLines_ReimbursesId",
                table: "TransactionLines",
                column: "ReimbursesId");

            migrationBuilder.AddForeignKey(
                name: "FK_TransactionLines_Transactions_ReimbursesId",
                table: "TransactionLines",
                column: "ReimbursesId",
                principalTable: "Transactions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.Sql(
                """
                UPDATE "TransactionLines"
                SET "ReimbursesId" = (SELECT t."ReimbursesId" FROM "Transactions" t WHERE t."Id" = "TransactionLines"."TransactionId")
                WHERE "ReimbursesId" IS NULL
                  AND EXISTS (SELECT 1 FROM "Transactions" t WHERE t."Id" = "TransactionLines"."TransactionId" AND t."ReimbursesId" IS NOT NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TransactionLines_Transactions_ReimbursesId",
                table: "TransactionLines");

            migrationBuilder.DropIndex(
                name: "IX_TransactionLines_ReimbursesId",
                table: "TransactionLines");

            migrationBuilder.DropColumn(
                name: "ReimbursesId",
                table: "TransactionLines");
        }
    }
}
