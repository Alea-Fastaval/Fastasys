using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Signup.Persistence;

internal sealed class SignupDbContext(DbContextOptions<SignupDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Signup";
    internal DbSet<SignupSettings> SignupSettings => Set<SignupSettings>();
    internal DbSet<SignupFormPage> SignupFormPages => Set<SignupFormPage>();
    internal DbSet<SignupConfigModule> SignupConfigModules => Set<SignupConfigModule>();

    internal DbSet<OwnedSignupSubmission> Submissions => Set<OwnedSignupSubmission>();
    internal DbSet<OwnedSignupConfirmationMailIntent> MailIntents => Set<OwnedSignupConfirmationMailIntent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SignupParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<OwnedSignupSubmission>(submission =>
        {
            submission.ToTable("signup_submissions");
            submission.HasIndex(s => s.Token).IsUnique();
            submission.HasOne<SignupParticipantReference>().WithMany().HasForeignKey(s => s.ParticipantId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OwnedSignupConfirmationMailIntent>(intent =>
        {
            intent.ToTable("signup_confirmation_mail_intents");
            intent.HasKey(mail => mail.SignupSubmissionId);
            intent.Property(mail => mail.SignupSubmissionId).ValueGeneratedNever();
            intent.Property(mail => mail.TemplateKey).HasMaxLength(100);
            intent.Property(mail => mail.Language).HasMaxLength(2);
            intent.Property(mail => mail.Kind).HasConversion<string>().HasMaxLength(16);
            intent.Property(mail => mail.State).HasConversion<string>().HasMaxLength(20);
            intent.Property(mail => mail.FailureReason).HasMaxLength(100);
            intent.HasIndex(mail => new { mail.State, mail.RecordedAt });
            intent.HasOne<OwnedSignupSubmission>().WithOne().HasForeignKey<OwnedSignupConfirmationMailIntent>(mail => mail.SignupSubmissionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SignupSettings>(settings =>
        {
            settings.Property(s => s.Id).ValueGeneratedNever();
            settings.Property(s => s.IsOpen).IsConcurrencyToken();
            settings.Property(s => s.DatesRevision).IsConcurrencyToken();
            settings.Property(s => s.SignupStartLocal).HasColumnType("timestamp without time zone");
            settings.Property(s => s.JuniorSignupStart).HasColumnType("timestamp without time zone");
            settings.HasData(new SignupSettings());
        });
    }
}


internal sealed class OwnedSignupSubmission : SignupSubmissionData;
internal sealed class OwnedSignupConfirmationMailIntent : SignupConfirmationMailIntentData
{
    public string? ProtectedSnapshot { get; set; }
    public Guid? DispatchLeaseId { get; set; }
    public DateTime? DispatchStartedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public int Attempts { get; set; }
    public string? FailureReason { get; set; }
}
internal sealed class SignupParticipantReference { public int Id { get; set; } }
