using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Participants.Persistence.Migrations;

[Migration("20270102120000_AddParticipantSignupAccess")]
public partial class AddParticipantSignupAccess
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        base.BuildTargetModel(modelBuilder);
        AddAccessModel(modelBuilder);
    }

    internal static void AddAccessModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("Fastasys.Modules.Participants.Persistence.ParticipantSignupAccess", row =>
        {
            row.Property<int>("ParticipantId").HasColumnType("integer");
            row.Property<string>("ReleaseVersion").IsRequired().HasMaxLength(64).HasColumnType("character varying(64)");
            row.Property<string>("CredentialVersion").IsRequired().HasMaxLength(64).HasColumnType("character varying(64)");
            row.Property<string>("TokenHash").HasMaxLength(64).HasColumnType("character varying(64)");
            row.Property<string>("ProtectedToken").HasColumnType("text");
            row.Property<DateTime>("ExpiresAt").HasColumnType("timestamp with time zone");
            row.Property<DateTime?>("RevokedAt").HasColumnType("timestamp with time zone");
            row.HasKey("ParticipantId");
            row.HasIndex("TokenHash").IsUnique();
            row.HasIndex("ExpiresAt");
            row.ToTable("participant_signup_access_links");
            row.HasOne("Fastasys.Modules.Participants.Persistence.Participant", null)
                .WithOne().HasForeignKey("Fastasys.Modules.Participants.Persistence.ParticipantSignupAccess", "ParticipantId")
                .OnDelete(DeleteBehavior.Cascade).IsRequired();
        });
    }
}
