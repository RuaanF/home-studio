using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeStudio.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSharedHome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SharedKey",
                table: "Projects",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // The Family project that is already shared keeps being the Family project, even if renamed later.
            migrationBuilder.Sql("""
                UPDATE "Projects" SET "SharedKey" = 'family'
                WHERE "Id" = (
                    SELECT "Id" FROM "Projects"
                    WHERE "Shared" AND "ArchivedAt" IS NULL
                    ORDER BY ("Name" = 'Family') DESC, "Position"
                    LIMIT 1);
                """);

            // Share Home: the first person's Home project becomes the shared one (so its cards stay put).
            // Anyone else's own Home project is folded into it: their Home cards move over and the
            // extra project is archived, so nobody sees two Homes. Nothing is deleted.
            migrationBuilder.Sql("""
                UPDATE "Projects" SET "Shared" = TRUE, "SharedKey" = 'home'
                WHERE "Id" = (
                    SELECT p."Id" FROM "Projects" p
                    JOIN "Users" u ON u."Id" = p."UserId"
                    WHERE p."Name" = 'Home' AND p."Space" = 0 AND p."ArchivedAt" IS NULL AND NOT p."Shared"
                    ORDER BY u."CreatedAt", p."Position"
                    LIMIT 1);

                UPDATE "Cards" SET "ProjectId" = (SELECT "Id" FROM "Projects" WHERE "SharedKey" = 'home')
                WHERE "ProjectId" IN (
                    SELECT "Id" FROM "Projects"
                    WHERE "Name" = 'Home' AND "Space" = 0 AND "ArchivedAt" IS NULL AND NOT "Shared")
                  AND EXISTS (SELECT 1 FROM "Projects" WHERE "SharedKey" = 'home');

                UPDATE "Projects" SET "ArchivedAt" = now()
                WHERE "Name" = 'Home' AND "Space" = 0 AND "ArchivedAt" IS NULL AND NOT "Shared"
                  AND EXISTS (SELECT 1 FROM "Projects" WHERE "SharedKey" = 'home');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Home goes back to belonging only to whoever owned it. Folded-in projects stay archived.
            migrationBuilder.Sql("""UPDATE "Projects" SET "Shared" = FALSE WHERE "SharedKey" = 'home';""");

            migrationBuilder.DropColumn(
                name: "SharedKey",
                table: "Projects");
        }
    }
}
