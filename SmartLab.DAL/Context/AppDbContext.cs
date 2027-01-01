using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using SmartLab.DAL.Entities;

namespace SmartLab.DAL.Context;

public partial class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<AuditLog> AuditLogs { get; set; }

    public virtual DbSet<BorrowHandoverPhoto> BorrowHandoverPhotos { get; set; }

    public virtual DbSet<BorrowItem> BorrowItems { get; set; }

    public virtual DbSet<BorrowRequest> BorrowRequests { get; set; }

    public virtual DbSet<BorrowReturnSlip> BorrowReturnSlips { get; set; }

    public virtual DbSet<BorrowReturnSlipItem> BorrowReturnSlipItems { get; set; }

    public virtual DbSet<Class> Classes { get; set; }

    public virtual DbSet<ClassStudent> ClassStudents { get; set; }

    public virtual DbSet<Component> Components { get; set; }

    public virtual DbSet<ComponentCategory> ComponentCategories { get; set; }

    public virtual DbSet<ComponentImage> ComponentImages { get; set; }

    public virtual DbSet<ComponentItem> ComponentItems { get; set; }

    public virtual DbSet<ComponentSpec> ComponentSpecs { get; set; }

    public virtual DbSet<ComponentTutorial> ComponentTutorials { get; set; }

    public virtual DbSet<ConsumableStock> ConsumableStocks { get; set; }

    public virtual DbSet<Course> Courses { get; set; }

    public virtual DbSet<InstructorProfile> InstructorProfiles { get; set; }

    public virtual DbSet<InventoryAudit> InventoryAudits { get; set; }

    public virtual DbSet<InventoryAuditCount> InventoryAuditCounts { get; set; }

    public virtual DbSet<InventoryAuditExtra> InventoryAuditExtras { get; set; }

    public virtual DbSet<InventoryTransaction> InventoryTransactions { get; set; }

    public virtual DbSet<IssueReport> IssueReports { get; set; }

    public virtual DbSet<LabRoom> LabRooms { get; set; }

    public virtual DbSet<LabRoomComponent> LabRoomComponents { get; set; }

    public virtual DbSet<LabRoomStaff> LabRoomStaffs { get; set; }

    public virtual DbSet<Notification> Notifications { get; set; }

    public virtual DbSet<Permission> Permissions { get; set; }

    public virtual DbSet<Project> Projects { get; set; }

    public virtual DbSet<ProjectComponent> ProjectComponents { get; set; }

    public virtual DbSet<ProjectSelfSuppliedItem> ProjectSelfSuppliedItems { get; set; }

    public virtual DbSet<Role> Roles { get; set; }

    public virtual DbSet<Semester> Semesters { get; set; }

    public virtual DbSet<StockDisposal> StockDisposals { get; set; }

    public virtual DbSet<StockDisposalItem> StockDisposalItems { get; set; }

    public virtual DbSet<StockReceipt> StockReceipts { get; set; }

    public virtual DbSet<StockReceiptItem> StockReceiptItems { get; set; }

    public virtual DbSet<StorageCabinet> StorageCabinets { get; set; }

    public virtual DbSet<StudentProfile> StudentProfiles { get; set; }

    public virtual DbSet<SystemSetting> SystemSettings { get; set; }

    public virtual DbSet<Team> Teams { get; set; }

    public virtual DbSet<TeamMember> TeamMembers { get; set; }

    public virtual DbSet<User> Users { get; set; }

    public virtual DbSet<UserRole> UserRoles { get; set; }

    public virtual DbSet<VerificationCode> VerificationCodes { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("citext");

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.AuditLogId).HasName("audit_logs_pkey");

            entity.ToTable("audit_logs");

            entity.HasIndex(e => e.CreatedAt, "ix_audit_logs_created_at");

            entity.HasIndex(e => e.UserId, "ix_audit_logs_user_id");

            entity.Property(e => e.AuditLogId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("audit_log_id");
            entity.Property(e => e.Action)
                .HasMaxLength(50)
                .HasColumnName("action");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.EntityId)
                .HasMaxLength(50)
                .HasColumnName("entity_id");
            entity.Property(e => e.EntityName)
                .HasMaxLength(100)
                .HasColumnName("entity_name");
            entity.Property(e => e.IpAddress)
                .HasMaxLength(45)
                .HasColumnName("ip_address");
            entity.Property(e => e.IsSuccess)
                .HasDefaultValue(true)
                .HasColumnName("is_success");
            entity.Property(e => e.NewValue)
                .HasColumnType("jsonb")
                .HasColumnName("new_value");
            entity.Property(e => e.OldValue)
                .HasColumnType("jsonb")
                .HasColumnName("old_value");
            entity.Property(e => e.UserAgent)
                .HasMaxLength(500)
                .HasColumnName("user_agent");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.AuditLogs)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("audit_logs_user_id_fkey");
        });

        modelBuilder.Entity<BorrowHandoverPhoto>(entity =>
        {
            entity.HasKey(e => e.PhotoId).HasName("borrow_handover_photos_pkey");

            entity.ToTable("borrow_handover_photos");

            entity.HasIndex(e => e.BorrowRequestId, "ix_borrow_handover_photos_request");

            entity.Property(e => e.PhotoId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("photo_id");
            entity.Property(e => e.AiDetail)
                .HasColumnType("jsonb")
                .HasColumnName("ai_detail");
            entity.Property(e => e.AiResult)
                .HasMaxLength(20)
                .HasColumnName("ai_result");
            entity.Property(e => e.BorrowRequestId).HasColumnName("borrow_request_id");
            entity.Property(e => e.OverrideReason)
                .HasMaxLength(500)
                .HasColumnName("override_reason");
            entity.Property(e => e.PhotoType)
                .HasMaxLength(20)
                .HasColumnName("photo_type");
            entity.Property(e => e.PhotoUrl)
                .HasMaxLength(500)
                .HasColumnName("photo_url");
            entity.Property(e => e.StorageKey)
                .HasMaxLength(255)
                .HasColumnName("storage_key");
            entity.Property(e => e.TakenAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("taken_at");
            entity.Property(e => e.TakenBy).HasColumnName("taken_by");

            entity.HasOne(d => d.BorrowRequest).WithMany(p => p.BorrowHandoverPhotos)
                .HasForeignKey(d => d.BorrowRequestId)
                .HasConstraintName("borrow_handover_photos_borrow_request_id_fkey");

            entity.HasOne(d => d.TakenByNavigation).WithMany(p => p.BorrowHandoverPhotos)
                .HasForeignKey(d => d.TakenBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("borrow_handover_photos_taken_by_fkey");
        });

        modelBuilder.Entity<BorrowItem>(entity =>
        {
            entity.HasKey(e => e.BorrowItemId).HasName("borrow_items_pkey");

            entity.ToTable("borrow_items");

            entity.HasIndex(e => e.ComponentItemId, "ix_borrow_items_component_item");

            entity.HasIndex(e => e.BorrowRequestId, "ix_borrow_items_request_id");

            entity.Property(e => e.BorrowItemId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("borrow_item_id");
            entity.Property(e => e.BorrowRequestId).HasColumnName("borrow_request_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.ComponentItemId).HasColumnName("component_item_id");
            entity.Property(e => e.IssuedAt).HasColumnName("issued_at");
            entity.Property(e => e.Quantity)
                .HasDefaultValue(1)
                .HasColumnName("quantity");
            entity.Property(e => e.ReturnCondition)
                .HasMaxLength(255)
                .HasColumnName("return_condition");
            entity.Property(e => e.ReturnPhotoId).HasColumnName("return_photo_id");
            entity.Property(e => e.ReturnedAt).HasColumnName("returned_at");
            entity.Property(e => e.ReturnedQuantity).HasColumnName("returned_quantity");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.BorrowRequest).WithMany(p => p.BorrowItems)
                .HasForeignKey(d => d.BorrowRequestId)
                .HasConstraintName("borrow_items_borrow_request_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.BorrowItems)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("borrow_items_component_id_fkey");

            entity.HasOne(d => d.ComponentItem).WithMany(p => p.BorrowItems)
                .HasForeignKey(d => d.ComponentItemId)
                .HasConstraintName("borrow_items_component_item_id_fkey");

            entity.HasOne(d => d.ReturnPhoto).WithMany(p => p.BorrowItems)
                .HasForeignKey(d => d.ReturnPhotoId)
                .HasConstraintName("borrow_items_return_photo_id_fkey");
        });

        modelBuilder.Entity<BorrowRequest>(entity =>
        {
            entity.HasKey(e => e.BorrowRequestId).HasName("borrow_requests_pkey");

            entity.ToTable("borrow_requests");

            entity.HasIndex(e => e.RequestCode, "borrow_requests_request_code_key").IsUnique();

            entity.HasIndex(e => e.RequesterId, "ix_borrow_requests_requester_id");

            entity.HasIndex(e => new { e.RoomId, e.Status }, "ix_borrow_requests_room_status");

            entity.HasIndex(e => e.Status, "ix_borrow_requests_status");

            entity.Property(e => e.BorrowRequestId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("borrow_request_id");
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at");
            entity.Property(e => e.BorrowDate).HasColumnName("borrow_date");
            entity.Property(e => e.ClassId).HasColumnName("class_id");
            entity.Property(e => e.DueDate).HasColumnName("due_date");
            entity.Property(e => e.ProjectId).HasColumnName("project_id");
            entity.Property(e => e.Purpose)
                .HasMaxLength(500)
                .HasColumnName("purpose");
            entity.Property(e => e.RejectReason)
                .HasMaxLength(500)
                .HasColumnName("reject_reason");
            entity.Property(e => e.RequestCode)
                .HasMaxLength(30)
                .HasColumnName("request_code");
            entity.Property(e => e.RequestDate)
                .HasDefaultValueSql("now()")
                .HasColumnName("request_date");
            entity.Property(e => e.RequesterId).HasColumnName("requester_id");
            entity.Property(e => e.ReturnedAt).HasColumnName("returned_at");
            entity.Property(e => e.ReviewComment)
                .HasMaxLength(255)
                .HasColumnName("review_comment");
            entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Class).WithMany(p => p.BorrowRequests)
                .HasForeignKey(d => d.ClassId)
                .HasConstraintName("borrow_requests_class_id_fkey");

            entity.HasOne(d => d.Project).WithMany(p => p.BorrowRequests)
                .HasForeignKey(d => d.ProjectId)
                .HasConstraintName("borrow_requests_project_id_fkey");

            entity.HasOne(d => d.Requester).WithMany(p => p.BorrowRequestRequesters)
                .HasForeignKey(d => d.RequesterId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("borrow_requests_requester_id_fkey");

            entity.HasOne(d => d.ReviewedByNavigation).WithMany(p => p.BorrowRequestReviewedByNavigations)
                .HasForeignKey(d => d.ReviewedBy)
                .HasConstraintName("borrow_requests_reviewed_by_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.BorrowRequests)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("borrow_requests_room_id_fkey");
        });

        modelBuilder.Entity<BorrowReturnSlip>(entity =>
        {
            entity.HasKey(e => e.ReturnSlipId).HasName("borrow_return_slips_pkey");

            entity.ToTable("borrow_return_slips");

            entity.HasIndex(e => e.SlipCode, "borrow_return_slips_slip_code_key").IsUnique();

            entity.HasIndex(e => e.BorrowRequestId, "ix_borrow_return_slips_request");

            entity.HasIndex(e => new { e.Status, e.AppointmentDate }, "ix_borrow_return_slips_status_date");

            entity.Property(e => e.ReturnSlipId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("return_slip_id");
            entity.Property(e => e.AppointmentDate).HasColumnName("appointment_date");
            entity.Property(e => e.BorrowRequestId).HasColumnName("borrow_request_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.Note)
                .HasMaxLength(500)
                .HasColumnName("note");
            entity.Property(e => e.ReceivedAt).HasColumnName("received_at");
            entity.Property(e => e.ReceivedBy).HasColumnName("received_by");
            entity.Property(e => e.ReviewComment)
                .HasMaxLength(500)
                .HasColumnName("review_comment");
            entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
            entity.Property(e => e.SlipCode)
                .HasMaxLength(20)
                .HasColumnName("slip_code");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.BorrowRequest).WithMany(p => p.BorrowReturnSlips)
                .HasForeignKey(d => d.BorrowRequestId)
                .HasConstraintName("borrow_return_slips_borrow_request_id_fkey");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.BorrowReturnSlipCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("borrow_return_slips_created_by_fkey");

            entity.HasOne(d => d.ReceivedByNavigation).WithMany(p => p.BorrowReturnSlipReceivedByNavigations)
                .HasForeignKey(d => d.ReceivedBy)
                .HasConstraintName("borrow_return_slips_received_by_fkey");

            entity.HasOne(d => d.ReviewedByNavigation).WithMany(p => p.BorrowReturnSlipReviewedByNavigations)
                .HasForeignKey(d => d.ReviewedBy)
                .HasConstraintName("borrow_return_slips_reviewed_by_fkey");
        });

        modelBuilder.Entity<BorrowReturnSlipItem>(entity =>
        {
            entity.HasKey(e => new { e.ReturnSlipId, e.BorrowItemId }).HasName("borrow_return_slip_items_pkey");

            entity.ToTable("borrow_return_slip_items");

            entity.HasIndex(e => e.BorrowItemId, "ix_borrow_return_slip_items_item");

            entity.Property(e => e.ReturnSlipId).HasColumnName("return_slip_id");
            entity.Property(e => e.BorrowItemId).HasColumnName("borrow_item_id");
            entity.Property(e => e.Quantity).HasColumnName("quantity");

            entity.HasOne(d => d.BorrowItem).WithMany(p => p.BorrowReturnSlipItems)
                .HasForeignKey(d => d.BorrowItemId)
                .HasConstraintName("borrow_return_slip_items_borrow_item_id_fkey");

            entity.HasOne(d => d.ReturnSlip).WithMany(p => p.BorrowReturnSlipItems)
                .HasForeignKey(d => d.ReturnSlipId)
                .HasConstraintName("borrow_return_slip_items_return_slip_id_fkey");
        });

        modelBuilder.Entity<Class>(entity =>
        {
            entity.HasKey(e => e.ClassId).HasName("classes_pkey");

            entity.ToTable("classes");

            entity.HasIndex(e => new { e.ClassCode, e.SemesterId }, "classes_class_code_semester_id_key").IsUnique();

            entity.HasIndex(e => e.CourseId, "ix_classes_course_id");

            entity.HasIndex(e => e.InstructorId, "ix_classes_instructor_id");

            entity.HasIndex(e => e.SemesterId, "ix_classes_semester_id");

            entity.Property(e => e.ClassId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("class_id");
            entity.Property(e => e.ClassCode)
                .HasMaxLength(20)
                .HasColumnName("class_code");
            entity.Property(e => e.CourseId).HasColumnName("course_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.InstructorId).HasColumnName("instructor_id");
            entity.Property(e => e.MaxStudents)
                .HasDefaultValue(30)
                .HasColumnName("max_students");
            entity.Property(e => e.MaxTeamSize).HasColumnName("max_team_size");
            entity.Property(e => e.MinTeamSize).HasColumnName("min_team_size");
            entity.Property(e => e.SemesterId).HasColumnName("semester_id");
            entity.Property(e => e.TeamFormationDeadline).HasColumnName("team_formation_deadline");

            entity.HasOne(d => d.Course).WithMany(p => p.Classes)
                .HasForeignKey(d => d.CourseId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("classes_course_id_fkey");

            entity.HasOne(d => d.Instructor).WithMany(p => p.Classes)
                .HasForeignKey(d => d.InstructorId)
                .HasConstraintName("classes_instructor_id_fkey");

            entity.HasOne(d => d.Semester).WithMany(p => p.Classes)
                .HasForeignKey(d => d.SemesterId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("classes_semester_id_fkey");
        });

        modelBuilder.Entity<ClassStudent>(entity =>
        {
            entity.HasKey(e => new { e.ClassId, e.StudentId }).HasName("class_students_pkey");

            entity.ToTable("class_students");

            entity.HasIndex(e => e.StudentId, "ix_class_students_student_id");

            entity.Property(e => e.ClassId).HasColumnName("class_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id");
            entity.Property(e => e.EnrolledAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("enrolled_at");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Studying'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Class).WithMany(p => p.ClassStudents)
                .HasForeignKey(d => d.ClassId)
                .HasConstraintName("class_students_class_id_fkey");

            entity.HasOne(d => d.Student).WithMany(p => p.ClassStudents)
                .HasForeignKey(d => d.StudentId)
                .HasConstraintName("class_students_student_id_fkey");
        });

        modelBuilder.Entity<Component>(entity =>
        {
            entity.HasKey(e => e.ComponentId).HasName("components_pkey");

            entity.ToTable("components");

            entity.HasIndex(e => e.ComponentCode, "components_component_code_key").IsUnique();

            entity.HasIndex(e => e.CategoryId, "ix_components_category_id");

            entity.Property(e => e.ComponentId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("component_id");
            entity.Property(e => e.CategoryId).HasColumnName("category_id");
            entity.Property(e => e.ComponentCode)
                .HasMaxLength(50)
                .HasColumnName("component_code");
            entity.Property(e => e.ComponentName)
                .HasMaxLength(150)
                .HasColumnName("component_name");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DatasheetStorageKey)
                .HasMaxLength(255)
                .HasColumnName("datasheet_storage_key");
            entity.Property(e => e.DatasheetUrl)
                .HasMaxLength(500)
                .HasColumnName("datasheet_url");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Manufacturer)
                .HasMaxLength(100)
                .HasColumnName("manufacturer");
            entity.Property(e => e.MinStock).HasColumnName("min_stock");
            entity.Property(e => e.ShortCode)
                .HasMaxLength(30)
                .HasComment("Short search code made from the name, like drug abbreviations (e.g. CBNDDA-DHT22); generated when the component is created, editable")
                .HasColumnName("short_code");
            entity.Property(e => e.TrackingType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'REUSABLE'::character varying")
                .HasColumnName("tracking_type");
            entity.Property(e => e.Unit)
                .HasMaxLength(20)
                .HasDefaultValueSql("'cái'::character varying")
                .HasColumnName("unit");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Category).WithMany(p => p.Components)
                .HasForeignKey(d => d.CategoryId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("components_category_id_fkey");
        });

        modelBuilder.Entity<ComponentCategory>(entity =>
        {
            entity.HasKey(e => e.CategoryId).HasName("component_categories_pkey");

            entity.ToTable("component_categories");

            entity.Property(e => e.CategoryId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("category_id");
            entity.Property(e => e.CategoryName)
                .HasMaxLength(100)
                .HasColumnName("category_name");
            entity.Property(e => e.Description)
                .HasMaxLength(255)
                .HasColumnName("description");
        });

        modelBuilder.Entity<ComponentImage>(entity =>
        {
            entity.HasKey(e => e.ImageId).HasName("component_images_pkey");

            entity.ToTable("component_images");

            entity.HasIndex(e => e.ComponentId, "ix_component_images_component_id");

            entity.Property(e => e.ImageId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("image_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ImageType)
                .HasMaxLength(20)
                .HasColumnName("image_type");
            entity.Property(e => e.ImageUrl)
                .HasMaxLength(500)
                .HasColumnName("image_url");
            entity.Property(e => e.IsPrimary)
                .HasDefaultValue(false)
                .HasColumnName("is_primary");
            entity.Property(e => e.StorageKey)
                .HasMaxLength(255)
                .HasColumnName("storage_key");

            entity.HasOne(d => d.Component).WithMany(p => p.ComponentImages)
                .HasForeignKey(d => d.ComponentId)
                .HasConstraintName("component_images_component_id_fkey");
        });

        modelBuilder.Entity<ComponentItem>(entity =>
        {
            entity.HasKey(e => e.ItemId).HasName("component_items_pkey");

            entity.ToTable("component_items");

            entity.HasIndex(e => e.ItemCode, "component_items_item_code_key").IsUnique();

            entity.HasIndex(e => e.CabinetId, "ix_component_items_cabinet_id");

            entity.HasIndex(e => e.ComponentId, "ix_component_items_component_id");

            entity.HasIndex(e => e.Status, "ix_component_items_status");

            entity.HasIndex(e => new { e.ComponentId, e.SerialNumber }, "ux_component_items_serial")
                .IsUnique()
                .HasFilter("((serial_number IS NOT NULL) AND ((status)::text <> ALL ((ARRAY['Retired'::character varying, 'Lost'::character varying])::text[])))");

            entity.Property(e => e.ItemId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("item_id");
            entity.Property(e => e.CabinetId).HasColumnName("cabinet_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.Condition)
                .HasMaxLength(255)
                .HasColumnName("condition");
            entity.Property(e => e.HardwareVersion)
                .HasMaxLength(50)
                .HasColumnName("hardware_version");
            entity.Property(e => e.ImportedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("imported_at");
            entity.Property(e => e.ItemCode)
                .HasMaxLength(60)
                .HasColumnName("item_code");
            entity.Property(e => e.Note)
                .HasMaxLength(255)
                .HasColumnName("note");
            entity.Property(e => e.PurchasePrice)
                .HasPrecision(12, 2)
                .HasColumnName("purchase_price");
            entity.Property(e => e.ReceiptItemId).HasColumnName("receipt_item_id");
            entity.Property(e => e.SerialNumber)
                .HasMaxLength(100)
                .HasColumnName("serial_number");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Available'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WarrantyExpiresAt).HasColumnName("warranty_expires_at");

            entity.HasOne(d => d.Cabinet).WithMany(p => p.ComponentItems)
                .HasForeignKey(d => d.CabinetId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("component_items_cabinet_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.ComponentItems)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("component_items_component_id_fkey");

            entity.HasOne(d => d.ReceiptItem).WithMany(p => p.ComponentItems)
                .HasForeignKey(d => d.ReceiptItemId)
                .HasConstraintName("component_items_receipt_item_id_fkey");
        });

        modelBuilder.Entity<ComponentSpec>(entity =>
        {
            entity.HasKey(e => e.SpecId).HasName("component_specs_pkey");

            entity.ToTable("component_specs");

            entity.HasIndex(e => e.ComponentId, "ix_component_specs_component_id");

            entity.Property(e => e.SpecId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("spec_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.SpecKey)
                .HasMaxLength(100)
                .HasColumnName("spec_key");
            entity.Property(e => e.SpecValue)
                .HasMaxLength(255)
                .HasColumnName("spec_value");
            entity.Property(e => e.Unit)
                .HasMaxLength(20)
                .HasColumnName("unit");

            entity.HasOne(d => d.Component).WithMany(p => p.ComponentSpecs)
                .HasForeignKey(d => d.ComponentId)
                .HasConstraintName("component_specs_component_id_fkey");
        });

        modelBuilder.Entity<ComponentTutorial>(entity =>
        {
            entity.HasKey(e => e.TutorialId).HasName("component_tutorials_pkey");

            entity.ToTable("component_tutorials");

            entity.Property(e => e.TutorialId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("tutorial_id");
            entity.Property(e => e.AuthorId).HasColumnName("author_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.Content).HasColumnName("content");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Title)
                .HasMaxLength(200)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.VideoUrl)
                .HasMaxLength(500)
                .HasColumnName("video_url");

            entity.HasOne(d => d.Author).WithMany(p => p.ComponentTutorials)
                .HasForeignKey(d => d.AuthorId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("component_tutorials_author_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.ComponentTutorials)
                .HasForeignKey(d => d.ComponentId)
                .HasConstraintName("component_tutorials_component_id_fkey");
        });

        modelBuilder.Entity<ConsumableStock>(entity =>
        {
            entity.HasKey(e => new { e.ComponentId, e.CabinetId }).HasName("consumable_stocks_pkey");

            entity.ToTable("consumable_stocks");

            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.CabinetId).HasColumnName("cabinet_id");
            entity.Property(e => e.Quantity)
                .HasDefaultValue(0)
                .HasColumnName("quantity");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Cabinet).WithMany(p => p.ConsumableStocks)
                .HasForeignKey(d => d.CabinetId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("consumable_stocks_cabinet_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.ConsumableStocks)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("consumable_stocks_component_id_fkey");
        });

        modelBuilder.Entity<Course>(entity =>
        {
            entity.HasKey(e => e.CourseId).HasName("courses_pkey");

            entity.ToTable("courses");

            entity.HasIndex(e => e.CourseCode, "courses_course_code_key").IsUnique();

            entity.HasIndex(e => e.RoomId, "ix_courses_room_id");

            entity.Property(e => e.CourseId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("course_id");
            entity.Property(e => e.CourseCode)
                .HasMaxLength(20)
                .HasColumnName("course_code");
            entity.Property(e => e.CourseName)
                .HasMaxLength(150)
                .HasColumnName("course_name");
            entity.Property(e => e.Credits).HasColumnName("credits");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.RoomId)
                .HasComment("Lab that serves the course: projects of its classes borrow only from this lab")
                .HasColumnName("room_id");

            entity.HasOne(d => d.Room).WithMany(p => p.Courses)
                .HasForeignKey(d => d.RoomId)
                .HasConstraintName("courses_room_id_fkey");
        });

        modelBuilder.Entity<InstructorProfile>(entity =>
        {
            entity.HasKey(e => e.InstructorProfileId).HasName("instructor_profiles_pkey");

            entity.ToTable("instructor_profiles");

            entity.HasIndex(e => e.InstructorCode, "instructor_profiles_instructor_code_key").IsUnique();

            entity.HasIndex(e => e.UserId, "instructor_profiles_user_id_key").IsUnique();

            entity.Property(e => e.InstructorProfileId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("instructor_profile_id");
            entity.Property(e => e.AcademicTitle)
                .HasMaxLength(50)
                .HasColumnName("academic_title");
            entity.Property(e => e.InstructorCode)
                .HasMaxLength(20)
                .HasColumnName("instructor_code");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithOne(p => p.InstructorProfile)
                .HasForeignKey<InstructorProfile>(d => d.UserId)
                .HasConstraintName("instructor_profiles_user_id_fkey");
        });

        modelBuilder.Entity<InventoryAudit>(entity =>
        {
            entity.HasKey(e => e.AuditId).HasName("inventory_audits_pkey");

            entity.ToTable("inventory_audits");

            entity.HasIndex(e => e.RoomId, "ix_inventory_audits_room_id");

            entity.Property(e => e.AuditId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("audit_id");
            entity.Property(e => e.AuditDate)
                .HasDefaultValueSql("now()")
                .HasColumnName("audit_date");
            entity.Property(e => e.AuditorId).HasColumnName("auditor_id");
            entity.Property(e => e.CabinetId).HasColumnName("cabinet_id");
            entity.Property(e => e.Draft)
                .HasComment("Counting saved halfway while InProgress: counted lines (component, quantity) and units ticked missing; cleared on submit")
                .HasColumnType("jsonb")
                .HasColumnName("draft");
            entity.Property(e => e.DraftSavedAt)
                .HasComment("When the draft was last saved")
                .HasColumnName("draft_saved_at");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.ReviewNote)
                .HasComment("Why the reviewer sent the count back (recount), or a note on approval")
                .HasColumnName("review_note");
            entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'InProgress'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.SubmittedAt).HasColumnName("submitted_at");
            entity.Property(e => e.TrackingType)
                .HasMaxLength(30)
                .HasColumnName("tracking_type");
            entity.Property(e => e.CategoryId).HasColumnName("category_id");

            entity.HasOne(d => d.Auditor).WithMany(p => p.InventoryAuditAuditors)
                .HasForeignKey(d => d.AuditorId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("inventory_audits_auditor_id_fkey");

            entity.HasOne(d => d.Cabinet).WithMany(p => p.InventoryAudits)
                .HasForeignKey(d => d.CabinetId)
                .HasConstraintName("inventory_audits_cabinet_id_fkey");

            entity.HasOne(d => d.ReviewedByNavigation).WithMany(p => p.InventoryAuditReviewedByNavigations)
                .HasForeignKey(d => d.ReviewedBy)
                .HasConstraintName("inventory_audits_reviewed_by_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.InventoryAudits)
                .HasForeignKey(d => d.RoomId)
                .HasConstraintName("inventory_audits_room_id_fkey");

            entity.HasOne(d => d.Category).WithMany()
                .HasForeignKey(d => d.CategoryId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("inventory_audits_category_id_fkey");

            entity.HasMany(d => d.Items).WithMany(p => p.Audits)
                .UsingEntity<Dictionary<string, object>>(
                    "InventoryAuditMissingItem",
                    r => r.HasOne<ComponentItem>().WithMany()
                        .HasForeignKey("ItemId")
                        .OnDelete(DeleteBehavior.ClientSetNull)
                        .HasConstraintName("inventory_audit_missing_items_item_id_fkey"),
                    l => l.HasOne<InventoryAudit>().WithMany()
                        .HasForeignKey("AuditId")
                        .HasConstraintName("inventory_audit_missing_items_audit_id_fkey"),
                    j =>
                    {
                        j.HasKey("AuditId", "ItemId").HasName("inventory_audit_missing_items_pkey");
                        j.ToTable("inventory_audit_missing_items", tb => tb.HasComment("Units reported missing in a submitted count; they become Lost only when the count is approved"));
                        j.IndexerProperty<Guid>("AuditId").HasColumnName("audit_id");
                        j.IndexerProperty<Guid>("ItemId").HasColumnName("item_id");
                    });
        });

        modelBuilder.Entity<InventoryAuditCount>(entity =>
        {
            entity.HasKey(e => new { e.AuditId, e.ComponentId }).HasName("inventory_audit_counts_pkey");

            entity.ToTable("inventory_audit_counts", tb => tb.HasComment("Consumable counts submitted for review; system_quantity is the stock when the count was submitted"));

            entity.Property(e => e.AuditId).HasColumnName("audit_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.CountedQuantity).HasColumnName("counted_quantity");
            entity.Property(e => e.SystemQuantity).HasColumnName("system_quantity");

            entity.HasOne(d => d.Audit).WithMany(p => p.InventoryAuditCounts)
                .HasForeignKey(d => d.AuditId)
                .HasConstraintName("inventory_audit_counts_audit_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.InventoryAuditCounts)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("inventory_audit_counts_component_id_fkey");
        });

        modelBuilder.Entity<InventoryAuditExtra>(entity =>
        {
            entity.HasKey(e => e.ExtraId).HasName("inventory_audit_extras_pkey");

            entity.ToTable("inventory_audit_extras");

            entity.HasIndex(e => e.AuditId, "ix_inventory_audit_extras_audit");

            entity.HasIndex(e => e.ReceiptId, "ix_inventory_audit_extras_receipt_id").HasFilter("(receipt_id IS NOT NULL)");

            entity.Property(e => e.ExtraId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("extra_id");
            entity.Property(e => e.AuditId).HasColumnName("audit_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ItemCode)
                .HasMaxLength(50)
                .HasColumnName("item_code");
            entity.Property(e => e.Note)
                .HasMaxLength(500)
                .HasColumnName("note");
            entity.Property(e => e.ReceiptId).HasColumnName("receipt_id");

            entity.HasOne(d => d.Audit).WithMany(p => p.InventoryAuditExtras)
                .HasForeignKey(d => d.AuditId)
                .HasConstraintName("inventory_audit_extras_audit_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.InventoryAuditExtras)
                .HasForeignKey(d => d.ComponentId)
                .HasConstraintName("inventory_audit_extras_component_id_fkey");

            entity.HasOne(d => d.Receipt).WithMany(p => p.InventoryAuditExtras)
                .HasForeignKey(d => d.ReceiptId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("inventory_audit_extras_receipt_id_fkey");
        });

        modelBuilder.Entity<InventoryTransaction>(entity =>
        {
            entity.HasKey(e => e.TransactionId).HasName("inventory_transactions_pkey");

            entity.ToTable("inventory_transactions");

            entity.HasIndex(e => e.AuditId, "ix_inventory_transactions_audit_id").HasFilter("(audit_id IS NOT NULL)");

            entity.HasIndex(e => e.BorrowRequestId, "ix_inventory_transactions_borrow_request").HasFilter("(borrow_request_id IS NOT NULL)");

            entity.HasIndex(e => e.ComponentId, "ix_inventory_transactions_component_id");

            entity.HasIndex(e => e.CreatedAt, "ix_inventory_transactions_created_at");

            entity.HasIndex(e => e.ItemId, "ix_inventory_transactions_item_id");

            entity.HasIndex(e => e.ReceiptId, "ix_inventory_transactions_receipt_id");

            entity.Property(e => e.TransactionId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("transaction_id");
            entity.Property(e => e.AuditId).HasColumnName("audit_id");
            entity.Property(e => e.BorrowRequestId).HasColumnName("borrow_request_id");
            entity.Property(e => e.CabinetId).HasColumnName("cabinet_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.QuantityChange).HasColumnName("quantity_change");
            entity.Property(e => e.Reason)
                .HasMaxLength(255)
                .HasColumnName("reason");
            entity.Property(e => e.ReceiptId).HasColumnName("receipt_id");
            entity.Property(e => e.Type)
                .HasMaxLength(30)
                .HasColumnName("type");

            entity.HasOne(d => d.Audit).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.AuditId)
                .HasConstraintName("inventory_transactions_audit_id_fkey");

            entity.HasOne(d => d.BorrowRequest).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.BorrowRequestId)
                .HasConstraintName("inventory_transactions_borrow_request_id_fkey");

            entity.HasOne(d => d.Cabinet).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.CabinetId)
                .HasConstraintName("inventory_transactions_cabinet_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("inventory_transactions_component_id_fkey");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("inventory_transactions_created_by_fkey");

            entity.HasOne(d => d.Item).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("inventory_transactions_item_id_fkey");

            entity.HasOne(d => d.Receipt).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.ReceiptId)
                .HasConstraintName("inventory_transactions_receipt_id_fkey");
        });

        modelBuilder.Entity<IssueReport>(entity =>
        {
            entity.HasKey(e => e.IssueReportId).HasName("issue_reports_pkey");

            entity.ToTable("issue_reports");

            entity.HasIndex(e => e.ComponentItemId, "ix_issue_reports_component_item");

            entity.Property(e => e.IssueReportId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("issue_report_id");
            entity.Property(e => e.BorrowItemId).HasColumnName("borrow_item_id");
            entity.Property(e => e.ComponentItemId).HasColumnName("component_item_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.ImageUrl)
                .HasMaxLength(500)
                .HasColumnName("image_url");
            entity.Property(e => e.IssueType)
                .HasMaxLength(20)
                .HasColumnName("issue_type");
            entity.Property(e => e.ReportedBy).HasColumnName("reported_by");
            entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");
            entity.Property(e => e.ResolvedBy).HasColumnName("resolved_by");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Open'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.BorrowItem).WithMany(p => p.IssueReports)
                .HasForeignKey(d => d.BorrowItemId)
                .HasConstraintName("issue_reports_borrow_item_id_fkey");

            entity.HasOne(d => d.ComponentItem).WithMany(p => p.IssueReports)
                .HasForeignKey(d => d.ComponentItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("issue_reports_component_item_id_fkey");

            entity.HasOne(d => d.ReportedByNavigation).WithMany(p => p.IssueReportReportedByNavigations)
                .HasForeignKey(d => d.ReportedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("issue_reports_reported_by_fkey");

            entity.HasOne(d => d.ResolvedByNavigation).WithMany(p => p.IssueReportResolvedByNavigations)
                .HasForeignKey(d => d.ResolvedBy)
                .HasConstraintName("issue_reports_resolved_by_fkey");
        });

        modelBuilder.Entity<LabRoom>(entity =>
        {
            entity.HasKey(e => e.RoomId).HasName("lab_rooms_pkey");

            entity.ToTable("lab_rooms");

            entity.HasIndex(e => e.RoomCode, "lab_rooms_room_code_key").IsUnique();

            entity.Property(e => e.RoomId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("room_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.RoomCode)
                .HasMaxLength(20)
                .HasColumnName("room_code");
            entity.Property(e => e.RoomName)
                .HasMaxLength(100)
                .HasColumnName("room_name");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Active'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<LabRoomComponent>(entity =>
        {
            entity.HasKey(e => new { e.RoomId, e.ComponentId }).HasName("lab_room_components_pkey");

            entity.ToTable("lab_room_components");

            entity.HasIndex(e => e.ComponentId, "ix_lab_room_components_component_id");

            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");

            entity.HasOne(d => d.Component).WithMany(p => p.LabRoomComponents)
                .HasForeignKey(d => d.ComponentId)
                .HasConstraintName("lab_room_components_component_id_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.LabRoomComponents)
                .HasForeignKey(d => d.RoomId)
                .HasConstraintName("lab_room_components_room_id_fkey");
        });

        modelBuilder.Entity<LabRoomStaff>(entity =>
        {
            entity.HasKey(e => new { e.RoomId, e.UserId }).HasName("lab_room_staff_pkey");

            entity.ToTable("lab_room_staff");

            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.AssignedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("assigned_at");

            entity.HasOne(d => d.Room).WithMany(p => p.LabRoomStaffs)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("lab_room_staff_room_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.LabRoomStaffs)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("lab_room_staff_user_id_fkey");
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(e => e.NotificationId).HasName("notifications_pkey");

            entity.ToTable("notifications");

            entity.HasIndex(e => new { e.UserId, e.CreatedAt }, "ix_notifications_user_created").IsDescending(false, true);

            entity.HasIndex(e => e.UserId, "ix_notifications_user_unread").HasFilter("(is_read = false)");

            entity.Property(e => e.NotificationId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("notification_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.IsRead)
                .HasDefaultValue(false)
                .HasColumnName("is_read");
            entity.Property(e => e.ReadAt).HasColumnName("read_at");
            entity.Property(e => e.RefId).HasColumnName("ref_id");
            entity.Property(e => e.RefType)
                .HasMaxLength(50)
                .HasColumnName("ref_type");
            entity.Property(e => e.Title)
                .HasMaxLength(300)
                .HasColumnName("title");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.Notifications)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("notifications_user_id_fkey");
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.HasKey(e => e.PermissionId).HasName("permissions_pkey");

            entity.ToTable("permissions");

            entity.HasIndex(e => e.PermissionCode, "permissions_permission_code_key").IsUnique();

            entity.Property(e => e.PermissionId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("permission_id");
            entity.Property(e => e.Module)
                .HasMaxLength(50)
                .HasColumnName("module");
            entity.Property(e => e.PermissionCode)
                .HasMaxLength(100)
                .HasColumnName("permission_code");
            entity.Property(e => e.PermissionName)
                .HasMaxLength(100)
                .HasColumnName("permission_name");
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.HasKey(e => e.ProjectId).HasName("projects_pkey");

            entity.ToTable("projects");

            entity.HasIndex(e => e.ClassId, "ix_projects_class_id");

            entity.HasIndex(e => e.OwnerId, "ix_projects_owner_id");

            entity.HasIndex(e => e.TeamId, "projects_team_id_key")
                .IsUnique()
                .HasFilter("(team_id IS NOT NULL)");

            entity.Property(e => e.ProjectId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("project_id");
            entity.Property(e => e.ClassId).HasColumnName("class_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DemoVideoUrl)
                .HasMaxLength(500)
                .HasColumnName("demo_video_url");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.FinalComment)
                .HasMaxLength(500)
                .HasColumnName("final_comment");
            entity.Property(e => e.FinalReviewedAt).HasColumnName("final_reviewed_at");
            entity.Property(e => e.FinalReviewedBy).HasColumnName("final_reviewed_by");
            entity.Property(e => e.FinalStatus)
                .HasMaxLength(20)
                .HasColumnName("final_status");
            entity.Property(e => e.FinalSubmittedAt).HasColumnName("final_submitted_at");
            entity.Property(e => e.GithubUrl)
                .HasMaxLength(500)
                .HasColumnName("github_url");
            entity.Property(e => e.OwnerId).HasColumnName("owner_id");
            entity.Property(e => e.ReportStorageKey)
                .HasMaxLength(255)
                .HasColumnName("report_storage_key");
            entity.Property(e => e.ReportUrl)
                .HasMaxLength(500)
                .HasColumnName("report_url");
            entity.Property(e => e.ReviewComment)
                .HasMaxLength(500)
                .HasColumnName("review_comment");
            entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
            entity.Property(e => e.SlideUrl)
                .HasMaxLength(500)
                .HasColumnName("slide_url");
            entity.Property(e => e.SourceCodeStorageKey)
                .HasMaxLength(255)
                .HasColumnName("source_code_storage_key");
            entity.Property(e => e.SourceCodeUrl)
                .HasMaxLength(500)
                .HasColumnName("source_code_url");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Draft'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.SubmittedAt).HasColumnName("submitted_at");
            entity.Property(e => e.TeamId).HasColumnName("team_id");
            entity.Property(e => e.Title)
                .HasMaxLength(200)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Class).WithMany(p => p.Projects)
                .HasForeignKey(d => d.ClassId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("projects_class_id_fkey");

            entity.HasOne(d => d.FinalReviewedByNavigation).WithMany(p => p.ProjectFinalReviewedByNavigations)
                .HasForeignKey(d => d.FinalReviewedBy)
                .HasConstraintName("projects_final_reviewed_by_fkey");

            entity.HasOne(d => d.Owner).WithMany(p => p.ProjectOwners)
                .HasForeignKey(d => d.OwnerId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("projects_owner_id_fkey");

            entity.HasOne(d => d.ReviewedByNavigation).WithMany(p => p.ProjectReviewedByNavigations)
                .HasForeignKey(d => d.ReviewedBy)
                .HasConstraintName("projects_reviewed_by_fkey");

            entity.HasOne(d => d.Team).WithOne(p => p.Project)
                .HasForeignKey<Project>(d => d.TeamId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("projects_team_id_fkey");
        });

        modelBuilder.Entity<ProjectComponent>(entity =>
        {
            entity.HasKey(e => new { e.ProjectId, e.ComponentId }).HasName("project_components_pkey");

            entity.ToTable("project_components");

            entity.Property(e => e.ProjectId).HasColumnName("project_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.Note)
                .HasMaxLength(255)
                .HasColumnName("note");
            entity.Property(e => e.Quantity)
                .HasDefaultValue(1)
                .HasColumnName("quantity");

            entity.HasOne(d => d.Component).WithMany(p => p.ProjectComponents)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("project_components_component_id_fkey");

            entity.HasOne(d => d.Project).WithMany(p => p.ProjectComponents)
                .HasForeignKey(d => d.ProjectId)
                .HasConstraintName("project_components_project_id_fkey");
        });

        modelBuilder.Entity<ProjectSelfSuppliedItem>(entity =>
        {
            entity.HasKey(e => e.ItemId).HasName("project_self_supplied_items_pkey");

            entity.ToTable("project_self_supplied_items", tb => tb.HasComment("Linh kien nhom tu mua (khong co trong kho), nhom truong nhap khi tao/sua project"));

            entity.HasIndex(e => e.ProjectId, "ix_project_self_supplied_items_project_id");

            entity.Property(e => e.ItemId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("item_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ItemName)
                .HasMaxLength(200)
                .HasColumnName("item_name");
            entity.Property(e => e.Note)
                .HasMaxLength(255)
                .HasColumnName("note");
            entity.Property(e => e.ProjectId).HasColumnName("project_id");
            entity.Property(e => e.Quantity)
                .HasDefaultValue(1)
                .HasColumnName("quantity");

            entity.HasOne(d => d.Project).WithMany(p => p.ProjectSelfSuppliedItems)
                .HasForeignKey(d => d.ProjectId)
                .HasConstraintName("project_self_supplied_items_project_id_fkey");
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.HasKey(e => e.RoleId).HasName("roles_pkey");

            entity.ToTable("roles");

            entity.HasIndex(e => e.RoleName, "roles_role_name_key").IsUnique();

            entity.Property(e => e.RoleId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("role_id");
            entity.Property(e => e.Description)
                .HasMaxLength(255)
                .HasColumnName("description");
            entity.Property(e => e.RoleName)
                .HasMaxLength(50)
                .HasColumnName("role_name");

            entity.HasMany(d => d.Permissions).WithMany(p => p.Roles)
                .UsingEntity<Dictionary<string, object>>(
                    "RolePermission",
                    r => r.HasOne<Permission>().WithMany()
                        .HasForeignKey("PermissionId")
                        .HasConstraintName("role_permissions_permission_id_fkey"),
                    l => l.HasOne<Role>().WithMany()
                        .HasForeignKey("RoleId")
                        .HasConstraintName("role_permissions_role_id_fkey"),
                    j =>
                    {
                        j.HasKey("RoleId", "PermissionId").HasName("role_permissions_pkey");
                        j.ToTable("role_permissions");
                        j.HasIndex(new[] { "PermissionId" }, "ix_role_permissions_perm_id");
                        j.IndexerProperty<Guid>("RoleId").HasColumnName("role_id");
                        j.IndexerProperty<Guid>("PermissionId").HasColumnName("permission_id");
                    });
        });

        modelBuilder.Entity<Semester>(entity =>
        {
            entity.HasKey(e => e.SemesterId).HasName("semesters_pkey");

            entity.ToTable("semesters");

            entity.HasIndex(e => e.SemesterCode, "semesters_semester_code_key").IsUnique();

            entity.Property(e => e.SemesterId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("semester_id");
            entity.Property(e => e.EndDate).HasColumnName("end_date");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.SemesterCode)
                .HasMaxLength(10)
                .HasColumnName("semester_code");
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.Term)
                .HasMaxLength(10)
                .HasColumnName("term");
            entity.Property(e => e.Year).HasColumnName("year");
        });

        modelBuilder.Entity<StockDisposal>(entity =>
        {
            entity.HasKey(e => e.DisposalId).HasName("stock_disposals_pkey");

            entity.ToTable("stock_disposals");

            entity.HasIndex(e => e.RoomId, "ix_stock_disposals_room_id");

            entity.HasIndex(e => e.Status, "ix_stock_disposals_status");

            entity.HasIndex(e => e.DisposalCode, "stock_disposals_disposal_code_key").IsUnique();

            entity.Property(e => e.DisposalId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("disposal_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.DisposalCode)
                .HasMaxLength(30)
                .HasColumnName("disposal_code");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.ReviewNote).HasColumnName("review_note");
            entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.StockDisposalCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_disposals_created_by_fkey");

            entity.HasOne(d => d.ReviewedByNavigation).WithMany(p => p.StockDisposalReviewedByNavigations)
                .HasForeignKey(d => d.ReviewedBy)
                .HasConstraintName("stock_disposals_reviewed_by_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.StockDisposals)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_disposals_room_id_fkey");
        });

        modelBuilder.Entity<StockDisposalItem>(entity =>
        {
            entity.HasKey(e => e.DisposalItemId).HasName("stock_disposal_items_pkey");

            entity.ToTable("stock_disposal_items");

            entity.HasIndex(e => e.DisposalId, "ix_stock_disposal_items_disposal_id");

            entity.Property(e => e.DisposalItemId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("disposal_item_id");
            entity.Property(e => e.CabinetId).HasColumnName("cabinet_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.DisposalId).HasColumnName("disposal_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.Quantity)
                .HasDefaultValue(1)
                .HasColumnName("quantity");

            entity.HasOne(d => d.Cabinet).WithMany(p => p.StockDisposalItems)
                .HasForeignKey(d => d.CabinetId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_disposal_items_cabinet_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.StockDisposalItems)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_disposal_items_component_id_fkey");

            entity.HasOne(d => d.Disposal).WithMany(p => p.StockDisposalItems)
                .HasForeignKey(d => d.DisposalId)
                .HasConstraintName("stock_disposal_items_disposal_id_fkey");

            entity.HasOne(d => d.Item).WithMany(p => p.StockDisposalItems)
                .HasForeignKey(d => d.ItemId)
                .HasConstraintName("stock_disposal_items_item_id_fkey");
        });

        modelBuilder.Entity<StockReceipt>(entity =>
        {
            entity.HasKey(e => e.ReceiptId).HasName("stock_receipts_pkey");

            entity.ToTable("stock_receipts");

            entity.HasIndex(e => e.ReceivedAt, "ix_stock_receipts_received_at");

            entity.HasIndex(e => e.ReceiptCode, "stock_receipts_receipt_code_key").IsUnique();

            entity.Property(e => e.ReceiptId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("receipt_id");
            entity.Property(e => e.CancelReason)
                .HasMaxLength(255)
                .HasColumnName("cancel_reason");
            entity.Property(e => e.CancelledAt).HasColumnName("cancelled_at");
            entity.Property(e => e.CancelledBy).HasColumnName("cancelled_by");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.InvoiceDate).HasColumnName("invoice_date");
            entity.Property(e => e.InvoiceNumber)
                .HasMaxLength(50)
                .HasColumnName("invoice_number");
            entity.Property(e => e.InvoiceStorageKey)
                .HasMaxLength(255)
                .HasColumnName("invoice_storage_key");
            entity.Property(e => e.InvoiceUrl)
                .HasMaxLength(500)
                .HasColumnName("invoice_url");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.ReceiptCode)
                .HasMaxLength(30)
                .HasColumnName("receipt_code");
            entity.Property(e => e.ReceivedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("received_at");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Completed'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.SupplierName)
                .HasMaxLength(150)
                .HasColumnName("supplier_name");
            entity.Property(e => e.TotalAmount)
                .HasPrecision(18, 2)
                .HasColumnName("total_amount");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasOne(d => d.CancelledByNavigation).WithMany(p => p.StockReceiptCancelledByNavigations)
                .HasForeignKey(d => d.CancelledBy)
                .HasConstraintName("stock_receipts_cancelled_by_fkey");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.StockReceiptCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_receipts_created_by_fkey");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.StockReceiptUpdatedByNavigations)
                .HasForeignKey(d => d.UpdatedBy)
                .HasConstraintName("stock_receipts_updated_by_fkey");
        });

        modelBuilder.Entity<StockReceiptItem>(entity =>
        {
            entity.HasKey(e => e.ReceiptItemId).HasName("stock_receipt_items_pkey");

            entity.ToTable("stock_receipt_items");

            entity.HasIndex(e => e.ComponentId, "ix_stock_receipt_items_component_id");

            entity.HasIndex(e => new { e.ReceiptId, e.ComponentId, e.CabinetId }, "ux_stock_receipt_items_line").IsUnique();

            entity.Property(e => e.ReceiptItemId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("receipt_item_id");
            entity.Property(e => e.CabinetId).HasColumnName("cabinet_id");
            entity.Property(e => e.ComponentId).HasColumnName("component_id");
            entity.Property(e => e.DocumentQuantity).HasColumnName("document_quantity");
            entity.Property(e => e.Quantity).HasColumnName("quantity");
            entity.Property(e => e.ReceiptId).HasColumnName("receipt_id");
            entity.Property(e => e.SubTotal)
                .HasPrecision(18, 2)
                .HasColumnName("sub_total");
            entity.Property(e => e.UnitPrice)
                .HasPrecision(18, 2)
                .HasColumnName("unit_price");

            entity.HasOne(d => d.Cabinet).WithMany(p => p.StockReceiptItems)
                .HasForeignKey(d => d.CabinetId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_receipt_items_cabinet_id_fkey");

            entity.HasOne(d => d.Component).WithMany(p => p.StockReceiptItems)
                .HasForeignKey(d => d.ComponentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_receipt_items_component_id_fkey");

            entity.HasOne(d => d.Receipt).WithMany(p => p.StockReceiptItems)
                .HasForeignKey(d => d.ReceiptId)
                .HasConstraintName("stock_receipt_items_receipt_id_fkey");
        });

        modelBuilder.Entity<StorageCabinet>(entity =>
        {
            entity.HasKey(e => e.CabinetId).HasName("storage_cabinets_pkey");

            entity.ToTable("storage_cabinets");

            entity.HasIndex(e => e.RoomId, "ix_storage_cabinets_room_id");

            entity.HasIndex(e => e.CabinetCode, "storage_cabinets_cabinet_code_key").IsUnique();

            entity.Property(e => e.CabinetId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("cabinet_id");
            entity.Property(e => e.CabinetCode)
                .HasMaxLength(20)
                .HasColumnName("cabinet_code");
            entity.Property(e => e.CabinetName)
                .HasMaxLength(100)
                .HasColumnName("cabinet_name");
            entity.Property(e => e.Location)
                .HasMaxLength(255)
                .HasColumnName("location");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Active'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.TrackingType)
                .HasMaxLength(20)
                .HasComment("Kind of component the cabinet is for; a stock receipt puts each line into the cabinet of its lab with the same tracking type. NULL = any kind")
                .HasColumnName("tracking_type");

            entity.HasOne(d => d.Room).WithMany(p => p.StorageCabinets)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("storage_cabinets_room_id_fkey");
        });

        modelBuilder.Entity<StudentProfile>(entity =>
        {
            entity.HasKey(e => e.StudentProfileId).HasName("student_profiles_pkey");

            entity.ToTable("student_profiles");

            entity.HasIndex(e => e.StudentCode, "student_profiles_student_code_key").IsUnique();

            entity.HasIndex(e => e.UserId, "student_profiles_user_id_key").IsUnique();

            entity.Property(e => e.StudentProfileId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("student_profile_id");
            entity.Property(e => e.Cohort)
                .HasMaxLength(10)
                .HasColumnName("cohort");
            entity.Property(e => e.Major)
                .HasMaxLength(100)
                .HasColumnName("major");
            entity.Property(e => e.StudentCode)
                .HasMaxLength(20)
                .HasColumnName("student_code");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithOne(p => p.StudentProfile)
                .HasForeignKey<StudentProfile>(d => d.UserId)
                .HasConstraintName("student_profiles_user_id_fkey");
        });

        modelBuilder.Entity<SystemSetting>(entity =>
        {
            entity.HasKey(e => e.SettingKey).HasName("system_settings_pkey");

            entity.ToTable("system_settings");

            entity.Property(e => e.SettingKey)
                .HasMaxLength(100)
                .HasColumnName("setting_key");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.SettingValue)
                .HasMaxLength(500)
                .HasColumnName("setting_value");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<Team>(entity =>
        {
            entity.HasKey(e => e.TeamId).HasName("teams_pkey");

            entity.ToTable("teams");

            entity.HasIndex(e => new { e.ClassId, e.TeamName }, "teams_class_id_team_name_key").IsUnique();

            entity.Property(e => e.TeamId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("team_id");
            entity.Property(e => e.ClassId).HasColumnName("class_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.LeaderId).HasColumnName("leader_id");
            entity.Property(e => e.LeaderTransferRequestedAt).HasColumnName("leader_transfer_requested_at");
            entity.Property(e => e.PendingLeaderId).HasColumnName("pending_leader_id");
            entity.Property(e => e.TeamName)
                .HasMaxLength(100)
                .HasColumnName("team_name");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Class).WithMany(p => p.Teams)
                .HasForeignKey(d => d.ClassId)
                .HasConstraintName("teams_class_id_fkey");

            entity.HasOne(d => d.Leader).WithMany(p => p.TeamLeaders)
                .HasForeignKey(d => d.LeaderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("teams_leader_id_fkey");

            entity.HasOne(d => d.PendingLeader).WithMany(p => p.TeamPendingLeaders)
                .HasForeignKey(d => d.PendingLeaderId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("teams_pending_leader_id_fkey");
        });

        modelBuilder.Entity<TeamMember>(entity =>
        {
            entity.HasKey(e => new { e.TeamId, e.StudentId }).HasName("team_members_pkey");

            entity.ToTable("team_members");

            entity.HasIndex(e => e.StudentId, "ix_team_members_student_id");

            entity.Property(e => e.TeamId).HasColumnName("team_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id");
            entity.Property(e => e.InvitedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("invited_at");
            entity.Property(e => e.RespondedAt).HasColumnName("responded_at");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Student).WithMany(p => p.TeamMembers)
                .HasForeignKey(d => d.StudentId)
                .HasConstraintName("team_members_student_id_fkey");

            entity.HasOne(d => d.Team).WithMany(p => p.TeamMembers)
                .HasForeignKey(d => d.TeamId)
                .HasConstraintName("team_members_team_id_fkey");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.UserId).HasName("users_pkey");

            entity.ToTable("users");

            entity.HasIndex(e => e.Email, "users_email_key").IsUnique();

            entity.HasIndex(e => e.Username, "users_username_key").IsUnique();

            entity.Property(e => e.UserId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("user_id");
            entity.Property(e => e.AvatarUrl)
                .HasMaxLength(500)
                .HasColumnName("avatar_url");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Email)
                .HasColumnType("citext")
                .HasColumnName("email");
            entity.Property(e => e.FullName)
                .HasMaxLength(100)
                .HasColumnName("full_name");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.LastLoginAt).HasColumnName("last_login_at");
            entity.Property(e => e.MustChangePassword)
                .HasDefaultValue(false)
                .HasColumnName("must_change_password");
            entity.Property(e => e.PasswordHash)
                .HasMaxLength(255)
                .HasColumnName("password_hash");
            entity.Property(e => e.PhoneNumber)
                .HasMaxLength(15)
                .HasColumnName("phone_number");
            entity.Property(e => e.TokenVersion)
                .HasDefaultValue(0)
                .HasColumnName("token_version");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.Username)
                .HasMaxLength(50)
                .HasColumnName("username");
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.HasKey(e => new { e.UserId, e.RoleId }).HasName("user_roles_pkey");

            entity.ToTable("user_roles");

            entity.HasIndex(e => e.RoleId, "ix_user_roles_role_id");

            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.RoleId).HasColumnName("role_id");
            entity.Property(e => e.AssignedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("assigned_at");

            entity.HasOne(d => d.Role).WithMany(p => p.UserRoles)
                .HasForeignKey(d => d.RoleId)
                .HasConstraintName("user_roles_role_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.UserRoles)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("user_roles_user_id_fkey");
        });

        modelBuilder.Entity<VerificationCode>(entity =>
        {
            entity.HasKey(e => e.VerificationCodeId).HasName("verification_codes_pkey");

            entity.ToTable("verification_codes");

            entity.HasIndex(e => new { e.UserId, e.Purpose, e.CreatedAt }, "ix_verification_codes_user_purpose").IsDescending(false, false, true);

            entity.Property(e => e.VerificationCodeId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("verification_code_id");
            entity.Property(e => e.AttemptCount)
                .HasDefaultValue(0)
                .HasColumnName("attempt_count");
            entity.Property(e => e.CodeHash)
                .HasMaxLength(255)
                .HasColumnName("code_hash");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.Purpose)
                .HasMaxLength(30)
                .HasColumnName("purpose");
            entity.Property(e => e.UsedAt).HasColumnName("used_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.VerificationCodes)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("verification_codes_user_id_fkey");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
