using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiagnosisRegistry.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Patients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceSystem = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    FileNumber = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Pesel = table.Column<string>(type: "TEXT", maxLength: 11, nullable: true),
                    FirstName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Patients", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Diagnoses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    PatientId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EncounterId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CodeSystem = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    IcdCode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    CodeDisplay = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    RecordedDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ClinicalStatus = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    VerificationStatus = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    OnsetDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    OnsetAgeYears = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceSystem = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    SourceRecordId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Diagnoses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Diagnoses_Patients_PatientId",
                        column: x => x.PatientId,
                        principalTable: "Patients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReportingSubmissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DiagnosisId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastAttemptAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportingSubmissions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReportingSubmissions_Diagnoses_DiagnosisId",
                        column: x => x.DiagnosisId,
                        principalTable: "Diagnoses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Diagnoses_IcdCode",
                table: "Diagnoses",
                column: "IcdCode");

            migrationBuilder.CreateIndex(
                name: "IX_Diagnoses_PatientId_RecordedDate",
                table: "Diagnoses",
                columns: new[] { "PatientId", "RecordedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Diagnoses_SourceSystem_SourceRecordId",
                table: "Diagnoses",
                columns: new[] { "SourceSystem", "SourceRecordId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Patients_Pesel",
                table: "Patients",
                column: "Pesel",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Patients_SourceSystem_FileNumber",
                table: "Patients",
                columns: new[] { "SourceSystem", "FileNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReportingSubmissions_DiagnosisId",
                table: "ReportingSubmissions",
                column: "DiagnosisId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportingSubmissions");

            migrationBuilder.DropTable(
                name: "Diagnoses");

            migrationBuilder.DropTable(
                name: "Patients");
        }
    }
}
