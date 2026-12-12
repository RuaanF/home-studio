using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeStudio.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddFamilySharing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Shared",
                table: "Projects",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "AssigneeId",
                table: "Cards",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Cards_AssigneeId",
                table: "Cards",
                column: "AssigneeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Cards_Users_AssigneeId",
                table: "Cards",
                column: "AssigneeId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Cards_Users_AssigneeId",
                table: "Cards");

            migrationBuilder.DropIndex(
                name: "IX_Cards_AssigneeId",
                table: "Cards");

            migrationBuilder.DropColumn(
                name: "Shared",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "AssigneeId",
                table: "Cards");
        }
    }
}
