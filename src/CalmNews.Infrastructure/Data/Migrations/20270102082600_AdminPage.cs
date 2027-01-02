using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CalmNews.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AdminPage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "admin_id",
                table: "profiles",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            migrationBuilder.AddColumn<string>(
                name: "invite_token",
                table: "profiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_admin",
                table: "profiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "email",
                table: "invites",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "sent_at",
                table: "invites",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_profiles_admin_id",
                table: "profiles",
                column: "admin_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_profiles_invite_token",
                table: "profiles",
                column: "invite_token");

            migrationBuilder.AddForeignKey(
                name: "fk_profiles_invites_invite_token",
                table: "profiles",
                column: "invite_token",
                principalTable: "invites",
                principalColumn: "token",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_profiles_invites_invite_token",
                table: "profiles");

            migrationBuilder.DropIndex(
                name: "ix_profiles_admin_id",
                table: "profiles");

            migrationBuilder.DropIndex(
                name: "ix_profiles_invite_token",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "admin_id",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "invite_token",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "is_admin",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "email",
                table: "invites");

            migrationBuilder.DropColumn(
                name: "sent_at",
                table: "invites");
        }
    }
}
