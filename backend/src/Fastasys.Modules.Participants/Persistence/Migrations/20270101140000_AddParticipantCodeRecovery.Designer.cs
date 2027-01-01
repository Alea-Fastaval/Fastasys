using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Participants.Persistence.Migrations;

[Migration("20270101140000_AddParticipantCodeRecovery")]
public partial class AddParticipantCodeRecovery
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        base.BuildTargetModel(modelBuilder);
        AddRecoveryModel(modelBuilder);
    }

    internal static void AddRecoveryModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("Fastasys.Modules.Participants.Persistence.ParticipantCodeRecovery", row =>
        {
            row.Property<int>("ParticipantId").HasColumnType("integer");
            row.Property<int>("SubmissionId").HasColumnType("integer");
            row.Property<string>("ReleaseVersion").IsRequired().HasMaxLength(64).HasColumnType("character varying(64)");
            row.Property<string>("TokenHash").HasMaxLength(64).HasColumnType("character varying(64)");
            row.Property<string>("CredentialVersion").HasMaxLength(64).HasColumnType("character varying(64)");
            row.Property<DateTime>("ExpiresAt").HasColumnType("timestamp with time zone");
            row.Property<string>("ProtectedSnapshot").HasColumnType("text");
            row.HasKey("ParticipantId");
            row.HasIndex("TokenHash").IsUnique();
            row.HasIndex("ExpiresAt");
            row.ToTable("participant_code_recoveries");
            row.HasOne("Fastasys.Modules.Participants.Persistence.Participant", null)
                .WithOne().HasForeignKey("Fastasys.Modules.Participants.Persistence.ParticipantCodeRecovery", "ParticipantId")
                .OnDelete(DeleteBehavior.Cascade).IsRequired();
        });
    }
}
