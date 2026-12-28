using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data.Seed;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Data;

public partial class FastasysDbContext(DbContextOptions<FastasysDbContext> options, IHttpContextAccessor? request = null) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Privilege> Privileges => Set<Privilege>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePrivilege> RolePrivileges => Set<RolePrivilege>();

    public DbSet<Participant> Participants => Set<Participant>();
    public DbSet<ParticipantCategory> ParticipantCategories => Set<ParticipantCategory>();
    public DbSet<OrganizerArea> OrganizerAreas => Set<OrganizerArea>();
    public DbSet<FestivalBudget> FestivalBudgets => Set<FestivalBudget>();
    public DbSet<FestivalReceipt> FestivalReceipts => Set<FestivalReceipt>();
    public DbSet<FestivalReceiptAllocation> FestivalReceiptAllocations => Set<FestivalReceiptAllocation>();
    public DbSet<FestivalReceiptAttachment> FestivalReceiptAttachments => Set<FestivalReceiptAttachment>();
    public DbSet<OrganizerAreaYear> OrganizerAreaYears => Set<OrganizerAreaYear>();
    public DbSet<AnnualCalendarEntry> AnnualCalendarEntries => Set<AnnualCalendarEntry>();
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<ActivityArtwork> ActivityArtworks => Set<ActivityArtwork>();
    public DbSet<ActivitySettings> ActivitySettings => Set<ActivitySettings>();
    public DbSet<SignupSettings> SignupSettings => Set<SignupSettings>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<ScheduleBlock> ScheduleBlocks => Set<ScheduleBlock>();
    public DbSet<ScenarioBallot> ScenarioBallots => Set<ScenarioBallot>();
    public DbSet<ScheduleSignup> ScheduleSignups => Set<ScheduleSignup>();
    public DbSet<Run> Runs => Set<Run>();
    public DbSet<RunSeat> RunSeats => Set<RunSeat>();

    public DbSet<IdCardTemplate> IdCardTemplates => Set<IdCardTemplate>();
    public DbSet<IdCardTemplateItem> IdCardTemplateItems => Set<IdCardTemplateItem>();
    public DbSet<ParticipantPhoto> ParticipantPhotos => Set<ParticipantPhoto>();

    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<ParticipantBankPayment> ParticipantBankPayments => Set<ParticipantBankPayment>();

    public DbSet<HeroForceCategory> HeroForceCategories => Set<HeroForceCategory>();
    public DbSet<HeroForceShift> HeroForceShifts => Set<HeroForceShift>();
    public DbSet<HeroStaffingRequest> HeroStaffingRequests => Set<HeroStaffingRequest>();
    public DbSet<HeroForceShiftParticipant> HeroForceShiftParticipants => Set<HeroForceShiftParticipant>();
    public DbSet<HeroTaskCategory> HeroTaskCategories => Set<HeroTaskCategory>();
    public DbSet<ParticipantHeroAvailability> ParticipantHeroAvailability => Set<ParticipantHeroAvailability>();

    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<LodgingAssignment> LodgingAssignments => Set<LodgingAssignment>();
    public DbSet<LodgingGroup> LodgingGroups => Set<LodgingGroup>();
    public DbSet<LodgingGroupMember> LodgingGroupMembers => Set<LodgingGroupMember>();
    public DbSet<RoomAttachment> RoomAttachments => Set<RoomAttachment>();
    public DbSet<RoomAttributeDefinition> RoomAttributeDefinitions => Set<RoomAttributeDefinition>();
    public DbSet<RoomAttributeValue> RoomAttributeValues => Set<RoomAttributeValue>();
    public DbSet<VenueRoomMap> VenueRoomMaps => Set<VenueRoomMap>();
    public DbSet<VenueRoomMapImage> VenueRoomMapImages => Set<VenueRoomMapImage>();
    public DbSet<FoodType> FoodTypes => Set<FoodType>();
    public DbSet<ParticipantFood> ParticipantFoods => Set<ParticipantFood>();
    public DbSet<FoodServing> FoodServings => Set<FoodServing>();
    public DbSet<FoodHandout> FoodHandouts => Set<FoodHandout>();
    public DbSet<FoodOffer> FoodOffers => Set<FoodOffer>();
    public DbSet<WearType> WearTypes => Set<WearType>();
    public DbSet<WearPrice> WearPrices => Set<WearPrice>();
    public DbSet<WearAttribute> WearAttributes => Set<WearAttribute>();
    public DbSet<WearVariantAttribute> WearVariantAttributes => Set<WearVariantAttribute>();
    public DbSet<ParticipantWearOrder> ParticipantWearOrders => Set<ParticipantWearOrder>();
    public DbSet<ParticipantWearOrderAttribute> ParticipantWearOrderAttributes => Set<ParticipantWearOrderAttribute>();
    public DbSet<WearImage> WearImages => Set<WearImage>();
    public DbSet<WearImageLink> WearImageLinks => Set<WearImageLink>();
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<TicketCategory> TicketCategories => Set<TicketCategory>();
    public DbSet<ParticipantTicket> ParticipantTickets => Set<ParticipantTicket>();

    public DbSet<SalesOutlet> SalesOutlets => Set<SalesOutlet>();
    public DbSet<SalesOutletMember> SalesOutletMembers => Set<SalesOutletMember>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Sale> Sales => Set<Sale>();

    public DbSet<Boardgame> Boardgames => Set<Boardgame>();
    public DbSet<BoardgameLoan> BoardgameLoans => Set<BoardgameLoan>();
    public DbSet<LoanItem> LoanItems => Set<LoanItem>();

    public DbSet<EmailTemplateOverride> EmailTemplateOverrides => Set<EmailTemplateOverride>();
    public DbSet<Newsletter> Newsletters => Set<Newsletter>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    public DbSet<SmsLog> SmsLogs => Set<SmsLog>();

    public DbSet<SignupFormPage> SignupFormPages => Set<SignupFormPage>();
    public DbSet<SignupConfigModule> SignupConfigModules => Set<SignupConfigModule>();
    public DbSet<SignupSubmission> SignupSubmissions => Set<SignupSubmission>();
    public DbSet<SignupConfirmationMailIntent> SignupConfirmationMailIntents => Set<SignupConfirmationMailIntent>();

    public DbSet<LogEntry> LogEntries => Set<LogEntry>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<LogEntry>().HasIndex(entry => entry.DateTime);
        modelBuilder.Entity<LogEntry>().HasIndex(entry => entry.ActorUserId);
        modelBuilder.Entity<AuditEntry>().HasIndex(entry => new { entry.OccurredAtUtc, entry.Id });

        modelBuilder.Entity<ScheduleBlock>(block =>
        {
            block.HasOne(b => b.Schedule).WithMany(s => s.AdditionalBlocks).HasForeignKey(b => b.ScheduleId);
            block.HasOne(b => b.Room).WithMany().HasForeignKey(b => b.RoomId).OnDelete(DeleteBehavior.Restrict);
            block.HasIndex(b => new { b.ScheduleId, b.StartTime }).IsUnique();
            block.ToTable(table => table.HasCheckConstraint("CK_schedule_blocks_time_order", "\"EndTime\" > \"StartTime\""));
        });

        modelBuilder.Entity<Schedule>()
            .HasOne(schedule => schedule.BriefingRoom)
            .WithMany()
            .HasForeignKey(schedule => schedule.BriefingRoomId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.ApplyConfiguration(new ActivityArtworkConfiguration());

        modelBuilder.Entity<Room>().ToTable("Rooms", table => table.HasCheckConstraint(
            "CK_Rooms_SleepingCapacity",
            """("AllowsSleeping" AND "SleepingCapacity" IS NOT NULL AND "SleepingCapacity" >= 0) OR (NOT "AllowsSleeping" AND "SleepingCapacity" IS NULL)"""));

        modelBuilder.Entity<Room>(room =>
        {
            room.Property(item => item.IsBookable).HasDefaultValue(true).HasSentinel(true);
            room.Property(item => item.LodgingRoomType).HasMaxLength(16);
            room.HasIndex(item => item.IsDefaultLodgingRoom).IsUnique().HasFilter(""" "IsDefaultLodgingRoom" """);
            room.ToTable("Rooms", table => table.HasCheckConstraint(
                "CK_Rooms_LodgingType",
                """
                ("LodgingRoomType" IS NULL OR "LodgingRoomType" IN ('regular', 'sober', 'youth', 'organizer', 'family'))
                AND (NOT "IsDefaultLodgingRoom" OR ("AllowsSleeping" AND "SleepingCapacity" > 0
                    AND "LodgingRoomType" IS NOT NULL AND "LodgingRoomType" = 'regular'))
                """));
        });

        modelBuilder.Entity<LodgingAssignment>(assignment =>
        {
            assignment.ToTable("lodging_assignments");
            assignment.HasKey(item => new { item.ParticipantId, item.Date });
            assignment.HasIndex(item => new { item.RoomId, item.Date });
            assignment.HasOne(item => item.Participant).WithMany().HasForeignKey(item => item.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            assignment.HasOne<Room>().WithMany().HasForeignKey(item => item.RoomId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LodgingGroup>().ToTable("lodging_groups");
        modelBuilder.Entity<LodgingGroupMember>(member =>
        {
            member.ToTable("lodging_group_members");
            member.HasKey(item => new { item.EditionStart, item.ParticipantId });
            member.HasOne<Participant>().WithMany().HasForeignKey(item => item.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            member.HasOne(item => item.Group).WithMany().HasForeignKey(item => item.GroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoomAttachment>(attachment =>
        {
            attachment.ToTable("room_attachments");
            attachment.HasOne<Room>().WithMany().HasForeignKey(item => item.RoomId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoomAttributeDefinition>(definition =>
        {
            definition.ToTable("RoomAttributeDefinitions", table => table.HasCheckConstraint(
                "CK_RoomAttributeDefinitions_Type", """ "Type" IN ('boolean', 'integer', 'text', 'longText', 'dropdown') """));
            definition.Property(d => d.Name).HasMaxLength(100);
            definition.Property(d => d.NameKey).HasMaxLength(160);
            definition.Property(d => d.Type).HasMaxLength(12);
            definition.Property(d => d.OptionsJson).HasColumnType("jsonb");
            definition.HasIndex(d => d.NameKey).IsUnique();
        });

        modelBuilder.Entity<RoomAttributeValue>(value =>
        {
            value.ToTable("RoomAttributeValues", table => table.HasCheckConstraint(
                "CK_RoomAttributeValues_OneValue",
                """num_nonnulls("BooleanValue", "IntegerValue", "TextValue") = 1 AND ("IntegerValue" IS NULL OR "IntegerValue" >= 0)"""));
            value.HasKey(v => new { v.RoomId, v.DefinitionId });
            value.Property(v => v.TextValue).HasMaxLength(4000);
            value.HasOne<Room>().WithMany(room => room.Attributes).HasForeignKey(v => v.RoomId).OnDelete(DeleteBehavior.Cascade);
            value.HasOne(v => v.Definition).WithMany().HasForeignKey(v => v.DefinitionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder
            .Entity<VenueRoomMapImage>()
            .HasOne<VenueRoomMap>()
            .WithOne()
            .HasForeignKey<VenueRoomMapImage>(image => image.MapId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ScenarioBallot>(ballot =>
        {
            ballot.HasKey(b => b.CodeHash);
            ballot.HasOne(b => b.Schedule)
                .WithMany()
                .HasForeignKey(b => b.ScheduleId)
                .OnDelete(DeleteBehavior.Restrict);
        });


        // A single row (ActivitySettings.SingletonId), seeded with the default karma points
        modelBuilder.Entity<ActivitySettings>(settings =>
        {
            settings.Property(s => s.Id).ValueGeneratedNever();
            settings.HasData(new ActivitySettings());
        });

        // A single row (SignupSettings.SingletonId), seeded closed
        modelBuilder.Entity<SignupSettings>(settings =>
        {
            settings.Property(s => s.Id).ValueGeneratedNever();
            settings.Property(s => s.IsOpen).IsConcurrencyToken();
            settings.Property(s => s.DatesRevision).IsConcurrencyToken();
            settings.Property(s => s.SignupStartLocal).HasColumnType("timestamp without time zone");
            settings.Property(s => s.JuniorSignupStart).HasColumnType("timestamp without time zone");
            settings.HasData(new SignupSettings());
        });

        modelBuilder.Entity<EmailTemplateOverride>(template =>
        {
            template.ToTable("email_template_overrides");
            template.HasKey(t => new { t.Key, t.Language });
            template.Property(t => t.Key).HasMaxLength(100);
            template.Property(t => t.Language).HasMaxLength(2);
            template.Property(t => t.Subject).HasMaxLength(200);
            template.Property(t => t.Body).HasMaxLength(20000);
            template.Property(t => t.Revision).IsConcurrencyToken();
        });

        // Composite Keys & Junction Tables (Provider agnostic)
        modelBuilder.Entity<UserRole>().HasKey(ur => new { ur.UserId, ur.RoleId });

        modelBuilder.Entity<RolePrivilege>().HasKey(rp => new { rp.RoleId, rp.PrivilegeId });

        modelBuilder.Entity<Payment>(payment =>
        {
            payment.Property(row => row.ProviderAccountReference).HasMaxLength(128);
            payment.Property(row => row.ProviderMemberId).HasMaxLength(128);
            payment.Property(row => row.ProviderInvoiceId).HasMaxLength(128);
            // Preserve the unconditional FK index for historical payments as well as the partial pilot index.
            payment.HasIndex(row => row.ParticipantId);
            // The hosted payment pilot needs a durable guard against duplicate concurrent invoice creation.
            payment.HasIndex(row => new { row.ParticipantId, row.PaymentProvider }).IsUnique()
                .HasFilter("\"PaymentProvider\" = 'ForeningLet' AND \"Status\" = 0");
            payment.HasIndex(row => new { row.PaymentProvider, row.ProviderAccountReference, row.ProviderInvoiceId }).IsUnique()
                .HasFilter("\"ProviderInvoiceId\" IS NOT NULL").HasDatabaseName("IX_Payments_ProviderAccountInvoice");
            payment.HasIndex(row => row.TransactionId).IsUnique().HasFilter("\"PaymentProvider\" = 'ForeningLet'");
        });

        modelBuilder.Entity<ParticipantBankPayment>(payment =>
        {
            payment.HasOne<Participant>().WithMany().HasForeignKey(row => row.ParticipantId).OnDelete(DeleteBehavior.Restrict);
            payment.HasIndex(row => new { row.FestivalYear, row.NormalizedReference }).IsUnique().HasFilter("\"ReversedAt\" IS NULL");
            payment.Property(row => row.ReversedAt).IsConcurrencyToken();
            payment.Property(row => row.BankReference).HasMaxLength(120);
            payment.Property(row => row.NormalizedReference).HasMaxLength(120);
            payment.Property(row => row.BankFee).HasPrecision(12, 2);
            payment.Property(row => row.Note).HasMaxLength(1000);
            payment.Property(row => row.ReversalReason).HasMaxLength(1000);
        });

        // The previous system deltagere: brugerkategori_id, country and game_id have foreign keys without ON DELETE CASCADE;
        // work_area has ON UPDATE CASCADE only
        modelBuilder.Entity<Participant>(participant =>
        {
            // Both the legacy check-in and audited bank records update the same whole-DKK balance.
            participant.Property(p => p.AmountPaid).IsConcurrencyToken();
            // A fully prepaid participant may check in without changing AmountPaid. Only one
            // concurrent transition may succeed, and an old undo must not erase a newer check-in.
            participant.Property(p => p.CheckedInAt).IsConcurrencyToken();
            participant.Property(p => p.PreferredLanguage).HasConversion<string>();
            participant.PrimitiveCollection(p => p.ActivityLanguages).ElementType().HasConversion<string>();
            participant.PrimitiveCollection(p => p.SleepingAreas).ElementType().HasConversion<string>();
            participant.HasOne(p => p.Category)
                .WithMany()
                .HasForeignKey(p => p.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            participant.HasOne(p => p.Country)
                .WithMany()
                .HasForeignKey(p => p.CountryCode)
                .OnDelete(DeleteBehavior.Restrict);
            participant.HasOne(p => p.OrganizerArea)
                .WithMany()
                .HasForeignKey(p => p.OrganizerAreaId)
                .OnDelete(DeleteBehavior.Restrict);
            participant.HasOne(p => p.ReportsToOrganizer)
                .WithMany()
                .HasForeignKey(p => p.ReportsToOrganizerId)
                .OnDelete(DeleteBehavior.SetNull);
            participant.HasOne(p => p.GameActivity)
                .WithMany()
                .HasForeignKey(p => p.GameActivityId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SalesOutlet>().HasIndex(outlet => outlet.NormalizedName).IsUnique();
            modelBuilder.Entity<SalesOutletMember>(member =>
            {
                member.HasKey(link => new { link.OutletId, link.UserId });
                member.HasOne(link => link.Outlet).WithMany(outlet => outlet.Members)
                    .HasForeignKey(link => link.OutletId).OnDelete(DeleteBehavior.Restrict);
                member.HasOne(link => link.User).WithMany()
                    .HasForeignKey(link => link.UserId).OnDelete(DeleteBehavior.Cascade);
                member.Property(link => link.Role).HasConversion<string>();
            });
            modelBuilder.Entity<Product>(product =>
            {
                product.HasOne(item => item.Outlet).WithMany()
                    .HasForeignKey(item => item.OutletId).OnDelete(DeleteBehavior.Restrict);
                product.HasIndex(item => new { item.OutletId, item.Sku }).IsUnique();
            });

            // The previous system participantidtemplates cascades on template delete: the participant gets the category's template
            participant.HasOne(p => p.IdCardTemplate)
                .WithMany()
                .HasForeignKey(p => p.IdCardTemplateId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // The previous system brugerkategorier_idtemplates cascades on template delete: the category has no template then
        modelBuilder.Entity<ParticipantCategory>()
            .HasOne(c => c.IdCardTemplate)
            .WithMany()
            .HasForeignKey(c => c.IdCardTemplateId)
            .OnDelete(DeleteBehavior.SetNull);

        // The previous system idtemplates_items cascades with its template
        modelBuilder.Entity<IdCardTemplateItem>(item =>
        {
            item.HasOne(i => i.Template)
                .WithMany(t => t.Items)
                .HasForeignKey(i => i.TemplateId)
                .OnDelete(DeleteBehavior.Cascade);
            item.Property(i => i.Type).HasConversion<string>();
            item.Property(i => i.DataSource).HasConversion<string>();
        });

        // The previous system participantphotoidentifiers cascades with the participant
        modelBuilder.Entity<ParticipantPhoto>()
            .HasOne(p => p.Participant)
            .WithOne()
            .HasForeignKey<ParticipantPhoto>(p => p.ParticipantId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ParticipantCategory>().HasData(ParticipantLookupSeed.Categories);
        modelBuilder.Entity<OrganizerArea>().HasData(ParticipantLookupSeed.OrganizerAreas);
        modelBuilder.Entity<OrganizerAreaYear>(year =>
        {
            year.HasKey(row => new { row.AreaId, row.Year });
            year.HasOne(row => row.Area).WithMany().HasForeignKey(row => row.AreaId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<OrganizerAreaAssignment>(assignment =>
        {
            assignment.Property(row => row.Name).HasMaxLength(150);
            assignment.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.SetNull);
            assignment.HasOne<OrganizerAreaYear>().WithMany(row => row.Contacts)
                .HasForeignKey(row => new { row.AreaId, row.Year }).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FestivalBudget>(budget =>
        {
            budget.HasKey(row => new { row.Year, row.ScopeId });
            budget.Property(row => row.Stamp).IsConcurrencyToken();
            budget.HasOne<OrganizerArea>().WithMany().HasForeignKey(row => row.AreaId).OnDelete(DeleteBehavior.Restrict);
            budget.Property(row => row.Stage).HasMaxLength(16);
            budget.ToTable(table => table.HasCheckConstraint("CK_festival_budgets_scope",
                """("ScopeId" = 0 AND "AreaId" IS NULL) OR ("ScopeId" > 0 AND "AreaId" IS NOT NULL AND "ScopeId" = "AreaId")"""));
        });
        modelBuilder.Entity<FestivalBudgetRevision>(revision =>
        {
            revision.HasKey(row => new { row.Year, row.ScopeId, row.Number });
            revision.HasOne<FestivalBudget>().WithMany(row => row.Revisions)
                .HasForeignKey(row => new { row.Year, row.ScopeId }).OnDelete(DeleteBehavior.Restrict);
            revision.Property(row => row.Action).HasMaxLength(20);
            revision.Property(row => row.Note).HasMaxLength(1000);
        });
        modelBuilder.Entity<FestivalReceipt>(receipt =>
        {
            receipt.HasIndex(row => new { row.Year, row.Date });
            receipt.Property(row => row.Stamp).IsConcurrencyToken();
            receipt.Property(row => row.Description).HasMaxLength(200);
            receipt.Property(row => row.Purchaser).HasMaxLength(150);
            receipt.Property(row => row.Note).HasMaxLength(1000);
            receipt.Property(row => row.VoidReason).HasMaxLength(1000);
            receipt.Property(row => row.Amount).HasPrecision(12, 2);
        });
        modelBuilder.Entity<FestivalReceiptAllocation>(allocation =>
        {
            allocation.HasKey(row => new { row.ReceiptId, row.ScopeId, row.BudgetLineId });
            allocation.HasOne(row => row.Receipt).WithMany(row => row.Allocations)
                .HasForeignKey(row => row.ReceiptId).OnDelete(DeleteBehavior.Restrict);
            allocation.Property(row => row.Post).HasMaxLength(120);
            allocation.Property(row => row.LineTitle).HasMaxLength(160);
            allocation.Property(row => row.Amount).HasPrecision(12, 2);
        });
        modelBuilder.Entity<FestivalReceiptAttachment>(attachment =>
        {
            attachment.HasKey(row => row.ReceiptId);
            attachment.HasOne<FestivalReceipt>().WithOne().HasForeignKey<FestivalReceiptAttachment>(row => row.ReceiptId)
                .OnDelete(DeleteBehavior.Restrict);
            attachment.Property(row => row.Extension).HasMaxLength(5);
        });
        modelBuilder.Entity<Country>().HasData(CountrySeed.All);

        modelBuilder.Entity<Activity>(activity =>
        {
            activity.Property(a => a.Type).HasConversion<string>();
            activity.Property(a => a.PlayerLanguage).HasConversion<string>();
            activity.Property(a => a.GameMasterLanguage).HasConversion<string>();
            activity.Property(a => a.AutoSignupCategory).HasConversion<string>();
        });

        // The previous system refuses to delete an activity that still has runs (afviklinger FK without cascade)
        modelBuilder
            .Entity<Schedule>()
            .HasOne(s => s.Activity)
            .WithMany(a => a.Schedules)
            .HasForeignKey(s => s.ActivityId)
            .OnDelete(DeleteBehavior.Restrict);

        // The previous system hold: unique (afvikling_id, holdnummer); its foreign keys have no ON DELETE CASCADE
        modelBuilder.Entity<Run>(run =>
        {
            run.HasOne(r => r.Schedule)
                .WithMany(s => s.Runs)
                .HasForeignKey(r => r.ScheduleId)
                .OnDelete(DeleteBehavior.Restrict);
            run.HasOne(r => r.Room).WithMany().HasForeignKey(r => r.RoomId).OnDelete(DeleteBehavior.Restrict);
            run.HasIndex(r => new { r.ScheduleId, r.Number }).IsUnique();
        });

        // The previous system pladser: primary key (hold_id, pladsnummer), unique (hold_id, deltager_id), no ON DELETE CASCADE
        modelBuilder.Entity<RunSeat>(seat =>
        {
            seat.HasKey(s => new { s.RunId, s.SeatNumber });
            seat.HasOne(s => s.Run)
                .WithMany(r => r.Seats)
                .HasForeignKey(s => s.RunId)
                .OnDelete(DeleteBehavior.Restrict);
            seat.HasOne(s => s.Participant)
                .WithMany()
                .HasForeignKey(s => s.ParticipantId)
                .OnDelete(DeleteBehavior.Restrict);
            seat.HasIndex(s => new { s.RunId, s.ParticipantId }).IsUnique();
            seat.Property(s => s.Role).HasConversion<string>();
        });

        // The previous system deltagere_tilmeldinger has the primary key (deltager_id, prioritet, afvikling_id) and foreign keys
        // without ON DELETE CASCADE. Agreed on 2026-11-13: the key is participant + schedule + role instead; deleting a
        // participant removes their wishes (the previous system's code does that), and a schedule with wishes can't be deleted.
        modelBuilder.Entity<ScheduleSignup>(signup =>
        {
            signup.HasKey(s => new { s.ParticipantId, s.ScheduleId, s.Role });
            signup.HasOne(s => s.Participant)
                .WithMany(p => p.Signups)
                .HasForeignKey(s => s.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            signup.HasOne(s => s.Schedule)
                .WithMany(s => s.Signups)
                .HasForeignKey(s => s.ScheduleId)
                .OnDelete(DeleteBehavior.Restrict);
            signup.Property(s => s.Role).HasConversion<string>();
        });

        modelBuilder.Entity<TicketType>(type =>
        {
            type.Property(t => t.Kind).HasConversion<string>();
            type.HasOne(t => t.TicketCategory)
                .WithMany()
                .HasForeignKey(t => t.TicketCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            type.Property(t => t.AgeGroup).HasConversion<string>().HasDefaultValue(TicketAgeGroup.All);
            // Existing types stay in the signup until someone unticks them. The sentinel makes EF send false: with the
            // CLR default (false) as sentinel, EF would leave false out of the insert and the database would store true.
            type.Property(t => t.IsOfferedInSignup).HasDefaultValue(true).HasSentinel(true);
        });

        // The token is what the client confirms with, so it must be unique. A participant's submissions go with the
        // participant when it is deleted: they hold the same personal data.
        modelBuilder.Entity<SignupSubmission>(submission =>
        {
            submission.HasIndex(s => s.Token).IsUnique();
            submission.HasOne(s => s.Participant)
                .WithMany()
                .HasForeignKey(s => s.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SignupConfirmationMailIntent>(intent =>
        {
            intent.ToTable("signup_confirmation_mail_intents");
            intent.HasKey(mail => mail.SignupSubmissionId);
            intent.Property(mail => mail.SignupSubmissionId).ValueGeneratedNever();
            intent.Property(mail => mail.TemplateKey).HasMaxLength(100);
            intent.Property(mail => mail.Language).HasMaxLength(2);
            intent.Property(mail => mail.Kind).HasConversion<string>().HasMaxLength(16);
            intent.Property(mail => mail.State).HasConversion<string>().HasMaxLength(20);
            intent.HasOne(mail => mail.SignupSubmission)
                .WithOne()
                .HasForeignKey<SignupConfirmationMailIntent>(mail => mail.SignupSubmissionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // The previous system deltagere_indgang has the primary key (deltager_id, indgang_id) and foreign keys without ON DELETE
        // CASCADE. Deleting a participant removes their tickets (the previous system's code does that); a ticket type that
        // participants have can't be deleted.
        modelBuilder.Entity<ParticipantTicket>(ticket =>
        {
            ticket.HasKey(t => new { t.ParticipantId, t.TicketTypeId });
            ticket.HasOne(t => t.Participant)
                .WithMany(p => p.Tickets)
                .HasForeignKey(t => t.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            ticket.HasOne(t => t.TicketType)
                .WithMany()
                .HasForeignKey(t => t.TicketTypeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<HeroStaffingRequest>(staffing =>
        {
            staffing.HasOne<OrganizerArea>().WithMany().HasForeignKey(row => row.OrganizerAreaId).OnDelete(DeleteBehavior.Restrict);
            staffing.Property(row => row.Revision).IsConcurrencyToken();
            staffing.Property(row => row.Title).HasMaxLength(120);
            staffing.Property(row => row.Description).HasMaxLength(500);
            staffing.Property(row => row.MeetingPlace).HasMaxLength(120);
        });
        modelBuilder.Entity<HeroForceShift>(shift =>
        {
            shift.HasOne(row => row.StaffingRequest).WithMany().HasForeignKey(row => row.StaffingRequestId).OnDelete(DeleteBehavior.Restrict);
            shift.Property(row => row.MeetingPlace).HasMaxLength(120);
        });
        modelBuilder.Entity<HeroForceShiftParticipant>().HasKey(gsp => new { gsp.ShiftId, gsp.ParticipantId });

        modelBuilder.Entity<HeroForceCategory>(category =>
        {
            category.HasIndex(c => c.AvailabilityCategoryId).IsUnique();
            category.HasOne(c => c.AvailabilityCategory)
                .WithMany()
                .HasForeignKey(c => c.AvailabilityCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The 7 the previous system categories are seeded with ids 1-7, so new categories start after them
        modelBuilder.Entity<HeroTaskCategory>(category =>
        {
            category.Property(c => c.Id).HasIdentityOptions(startValue: HeroTaskCategory.FirstNewId);
            category.HasData(HeroSeed.Categories);
        });

        modelBuilder
            .Entity<ParticipantFood>()
            .HasKey(pf => new
            {
                pf.ParticipantId,
                pf.FoodTypeId,
                pf.Date,
            });

        modelBuilder.Entity<FoodType>().Property(food => food.MealPeriod).HasConversion<string>();
        modelBuilder.Entity<FoodType>().Property(food => food.Diet).HasConversion<string>();
        modelBuilder.Entity<FoodServing>().Property(serving => serving.MealPeriod).HasConversion<string>();
        modelBuilder.Entity<FoodServing>().HasIndex(serving => new { serving.Date, serving.MealPeriod }).IsUnique();
        modelBuilder.Entity<FoodServing>().HasMany(serving => serving.FoodTypes).WithMany().UsingEntity("FoodServingTypes");
        modelBuilder.Entity<FoodHandout>().HasOne(handout => handout.Order).WithMany(order => order.Handouts)
            .HasForeignKey(handout => new { handout.ParticipantId, handout.FoodTypeId, handout.OrderDate });
        modelBuilder.Entity<FoodOffer>().HasOne(offer => offer.Order).WithMany(order => order.Offers)
            .HasForeignKey(offer => new { offer.ParticipantId, offer.FoodTypeId, offer.OrderDate });

        // The previous system deltagere_gdstilmeldinger: primary key (deltager_id, period, category_id), foreign keys without ON
        // DELETE CASCADE. Deleting a participant removes their availability (the previous system's code does that,
        // Deltagere::removeDiySignup); a category that is used can't be deleted. "Any category" (the previous system 0) is a missing
        // category, unique like any other.
        modelBuilder.Entity<ParticipantHeroAvailability>(availability =>
        {
            availability.Property(a => a.Period).HasConversion<string>();
            availability
                .HasOne(a => a.Participant)
                .WithMany(p => p.HeroAvailability)
                .HasForeignKey(a => a.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            availability
                .HasOne(a => a.Category)
                .WithMany()
                .HasForeignKey(a => a.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            availability
                .HasIndex(a => new
                {
                    a.ParticipantId,
                    a.Date,
                    a.Period,
                    a.CategoryId,
                })
                .IsUnique()
                .AreNullsDistinct(false);
        });

        // The previous system wearpriser: unique (wear_id, brugerkategori_id), foreign keys without ON DELETE CASCADE; the previous system deleted
        // a wear type's prices before the type. A price that participants have ordered can't be deleted.
        modelBuilder.Entity<WearPrice>(price =>
        {
            price.HasOne(p => p.WearType)
                .WithMany(w => w.Prices)
                .HasForeignKey(p => p.WearTypeId)
                .OnDelete(DeleteBehavior.Cascade);
            price.HasOne(p => p.ParticipantCategory)
                .WithMany()
                .HasForeignKey(p => p.ParticipantCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            price.HasIndex(p => new { p.WearTypeId, p.ParticipantCategoryId }).IsUnique();
        });

        // The 19 the previous system sizes are seeded with ids 1-19, so new attributes start after them
        modelBuilder.Entity<WearAttribute>(attribute =>
        {
            attribute.Property(a => a.Kind).HasConversion<string>();
            attribute.Property(a => a.Id).HasIdentityOptions(startValue: WearAttribute.FirstNewId);
            attribute.HasData(WearSeed.Sizes);
        });

        // The previous system wear_attribute_available: primary key (wear_id, attribute_id, variant), both foreign keys ON DELETE
        // CASCADE. The previous system has no way to delete an attribute, so the attribute side is RESTRICT here.
        modelBuilder.Entity<WearVariantAttribute>(variant =>
        {
            variant.HasKey(v => new { v.WearTypeId, v.Variant, v.AttributeId });
            variant.HasOne(v => v.WearType)
                .WithMany(w => w.VariantAttributes)
                .HasForeignKey(v => v.WearTypeId)
                .OnDelete(DeleteBehavior.Cascade);
            variant.HasOne(v => v.Attribute)
                .WithMany()
                .HasForeignKey(v => v.AttributeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The previous system deltagere_wear_order: foreign keys without ON DELETE CASCADE. Deleting a participant removes their
        // orders (the previous system's code does that, Deltagere::removeAllWear); an ordered price can't be deleted.
        modelBuilder.Entity<ParticipantWearOrder>(order =>
        {
            order.HasOne(o => o.Participant)
                .WithMany(p => p.WearOrders)
                .HasForeignKey(o => o.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            order.HasOne(o => o.WearPrice)
                .WithMany()
                .HasForeignKey(o => o.WearPriceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The previous system deltagere_wear_order_attributes: primary key (order_id, attribute_id), cascades with the order
        modelBuilder.Entity<ParticipantWearOrderAttribute>(attribute =>
        {
            attribute.HasKey(a => new { a.OrderId, a.AttributeId });
            attribute.HasOne(a => a.Order)
                .WithMany(o => o.Attributes)
                .HasForeignKey(a => a.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
            attribute.HasOne(a => a.Attribute)
                .WithMany()
                .HasForeignKey(a => a.AttributeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The previous system refused to upload a second file with the same name
        modelBuilder.Entity<WearImage>().HasIndex(i => i.FileName).IsUnique();

        // The previous system wear_image_connection: primary key (image_id, wear_id, attribute_id), cascades with the image and the
        // wear type. "Alle" was a special attribute row; here it is a missing attribute, unique like any other.
        modelBuilder.Entity<WearImageLink>(link =>
        {
            link.HasOne(l => l.WearImage)
                .WithMany()
                .HasForeignKey(l => l.WearImageId)
                .OnDelete(DeleteBehavior.Cascade);
            link.HasOne(l => l.WearType)
                .WithMany(w => w.ImageLinks)
                .HasForeignKey(l => l.WearTypeId)
                .OnDelete(DeleteBehavior.Cascade);
            link.HasOne(l => l.Attribute)
                .WithMany()
                .HasForeignKey(l => l.AttributeId)
                .OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => new { l.WearImageId, l.WearTypeId, l.AttributeId }).IsUnique().AreNullsDistinct(false);
        });
    }
}
