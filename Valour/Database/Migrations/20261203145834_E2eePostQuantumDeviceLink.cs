using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Valour.Database.Migrations
{
    /// <inheritdoc />
    public partial class E2eePostQuantumDeviceLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "device_pq_encrypt_public_key",
                table: "e2ee_device_link_sessions",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "device_pq_sign_public_key",
                table: "e2ee_device_link_sessions",
                type: "bytea",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "device_pq_encrypt_public_key",
                table: "e2ee_device_link_sessions");

            migrationBuilder.DropColumn(
                name: "device_pq_sign_public_key",
                table: "e2ee_device_link_sessions");
        }
    }
}
