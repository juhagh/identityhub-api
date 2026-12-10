using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IdentityHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HashRefreshTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "ReplacedByToken",
                table: "RefreshTokens",
                newName: "ReplacedByTokenHash");

            migrationBuilder.RenameColumn(
                name: "Token",
                table: "RefreshTokens",
                newName: "TokenHash");
            
            migrationBuilder.RenameIndex(
                name: "IX_RefreshTokens_Token",
                newName: "IX_RefreshTokens_TokenHash",
                table: "RefreshTokens");

            migrationBuilder.Sql("""
                                 UPDATE "RefreshTokens"
                                 SET "ReplacedByTokenHash" = encode(sha256(convert_to("ReplacedByTokenHash", 'UTF8')), 'base64')
                                 WHERE "ReplacedByTokenHash" IS NOT NULL;
                                 """);
            
            migrationBuilder.Sql("""
                                 UPDATE "RefreshTokens" 
                                 SET "TokenHash" = encode(sha256(convert_to("TokenHash", 'UTF8')), 'base64');
                                 """);

            migrationBuilder.AlterColumn<string>(
                name: "ReplacedByTokenHash",
                table: "RefreshTokens",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true,
                oldType: "character varying(256)",
                oldMaxLength: 256,
                oldNullable: true);
            
            migrationBuilder.AlterColumn<string>(
                name: "TokenHash",
                table: "RefreshTokens",
                type: "character varying(128)",
                maxLength: 128,
                oldType: "character varying(256)",
                oldMaxLength: 256);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Deleting all rows because hashed tokens cannot be turned back to raw tokens.
            migrationBuilder.Sql("""DELETE FROM "RefreshTokens";""");
            
            migrationBuilder.AlterColumn<string>(
                name: "ReplacedByTokenHash",
                table: "RefreshTokens",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true,
                oldType: "character varying(128)",
                oldMaxLength: 128,
                oldNullable: true);
            
            migrationBuilder.AlterColumn<string>(
                name: "TokenHash",
                table: "RefreshTokens",
                type: "character varying(256)",
                maxLength: 256,
                oldType: "character varying(128)",
                oldMaxLength: 128);
            
            migrationBuilder.RenameIndex(
                name: "IX_RefreshTokens_TokenHash",
                newName: "IX_RefreshTokens_Token",
                table: "RefreshTokens");
            
            migrationBuilder.RenameColumn(
                name: "TokenHash",
                table: "RefreshTokens",
                newName: "Token");
            
            migrationBuilder.RenameColumn(
                name: "ReplacedByTokenHash",
                table: "RefreshTokens",
                newName: "ReplacedByToken");
        }
    }
}
