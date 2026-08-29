using DiagnosisRegistry.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace DiagnosisRegistry.Api.Infrastructure;

public class RegistryDbContext : DbContext
{
    public RegistryDbContext(DbContextOptions<RegistryDbContext> options)
        : base(options)
    {
    }

    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Diagnosis> Diagnoses => Set<Diagnosis>();
    public DbSet<ReportingSubmission> ReportingSubmissions => Set<ReportingSubmission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Patient>(patient =>
        {
            patient.Property(p => p.SourceSystem).HasMaxLength(16);
            patient.Property(p => p.FileNumber).HasMaxLength(64);
            patient.Property(p => p.Pesel).HasMaxLength(11);
            patient.Property(p => p.FirstName).HasMaxLength(100);
            patient.Property(p => p.LastName).HasMaxLength(100);

            // Ten sam numer kartoteki w SYS-A i SYS-B to dwie różne osoby,
            // więc unikatowość obejmuje parę (system, numer).
            patient.HasIndex(p => new { p.SourceSystem, p.FileNumber }).IsUnique();
            patient.HasIndex(p => p.Pesel).IsUnique();
        });

        modelBuilder.Entity<Diagnosis>(diagnosis =>
        {
            diagnosis.Property(d => d.CodeSystem).HasMaxLength(256);
            diagnosis.Property(d => d.IcdCode).HasMaxLength(16);
            diagnosis.Property(d => d.CodeDisplay).HasMaxLength(512);
            diagnosis.Property(d => d.EncounterId).HasMaxLength(64);
            diagnosis.Property(d => d.SourceSystem).HasMaxLength(16);
            diagnosis.Property(d => d.SourceRecordId).HasMaxLength(64);
            diagnosis.Property(d => d.ClinicalStatus).HasConversion<string>().HasMaxLength(16);
            diagnosis.Property(d => d.VerificationStatus).HasConversion<string>().HasMaxLength(16);

            diagnosis.HasOne(d => d.Patient)
                .WithMany(p => p.Diagnoses)
                .HasForeignKey(d => d.PatientId)
                .OnDelete(DeleteBehavior.Restrict);

            // Klucz idempotencji: drugi przyjazd tego samego rekordu źródłowego
            // nie może utworzyć kopii.
            diagnosis.HasIndex(d => new { d.SourceSystem, d.SourceRecordId }).IsUnique();
            diagnosis.HasIndex(d => new { d.PatientId, d.RecordedDate });
            diagnosis.HasIndex(d => d.IcdCode);
        });

        modelBuilder.Entity<ReportingSubmission>(submission =>
        {
            submission.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
            submission.Property(s => s.LastError).HasMaxLength(1024);

            submission.HasOne(s => s.Diagnosis)
                .WithOne(d => d.Reporting)
                .HasForeignKey<ReportingSubmission>(s => s.DiagnosisId)
                .OnDelete(DeleteBehavior.Cascade);

            submission.HasIndex(s => s.DiagnosisId).IsUnique();
        });
    }
}
