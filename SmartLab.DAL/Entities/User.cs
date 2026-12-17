using System;
using System.Collections.Generic;

namespace SmartLab.DAL.Entities;

public partial class User
{
    public Guid UserId { get; set; }

    public string Username { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string PasswordHash { get; set; } = null!;

    public string FullName { get; set; } = null!;

    public string? PhoneNumber { get; set; }

    public string? AvatarUrl { get; set; }

    public bool IsActive { get; set; }

    public DateTime? LastLoginAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public int TokenVersion { get; set; }

    public bool MustChangePassword { get; set; }

    public virtual ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();

    public virtual ICollection<BorrowHandoverPhoto> BorrowHandoverPhotos { get; set; } = new List<BorrowHandoverPhoto>();

    public virtual ICollection<BorrowRequest> BorrowRequestRequesters { get; set; } = new List<BorrowRequest>();

    public virtual ICollection<BorrowRequest> BorrowRequestReviewedByNavigations { get; set; } = new List<BorrowRequest>();

    public virtual ICollection<BorrowReturnSlip> BorrowReturnSlipCreatedByNavigations { get; set; } = new List<BorrowReturnSlip>();

    public virtual ICollection<BorrowReturnSlip> BorrowReturnSlipReceivedByNavigations { get; set; } = new List<BorrowReturnSlip>();

    public virtual ICollection<BorrowReturnSlip> BorrowReturnSlipReviewedByNavigations { get; set; } = new List<BorrowReturnSlip>();

    public virtual ICollection<ComponentTutorial> ComponentTutorials { get; set; } = new List<ComponentTutorial>();

    public virtual InstructorProfile? InstructorProfile { get; set; }

    public virtual ICollection<InventoryAudit> InventoryAuditAuditors { get; set; } = new List<InventoryAudit>();

    public virtual ICollection<InventoryAudit> InventoryAuditReviewedByNavigations { get; set; } = new List<InventoryAudit>();

    public virtual ICollection<InventoryTransaction> InventoryTransactions { get; set; } = new List<InventoryTransaction>();

    public virtual ICollection<IssueReport> IssueReportReportedByNavigations { get; set; } = new List<IssueReport>();

    public virtual ICollection<IssueReport> IssueReportResolvedByNavigations { get; set; } = new List<IssueReport>();

    public virtual ICollection<LabRoomStaff> LabRoomStaffs { get; set; } = new List<LabRoomStaff>();

    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    public virtual ICollection<Project> ProjectFinalReviewedByNavigations { get; set; } = new List<Project>();

    public virtual ICollection<Project> ProjectOwners { get; set; } = new List<Project>();

    public virtual ICollection<Project> ProjectReviewedByNavigations { get; set; } = new List<Project>();

    public virtual ICollection<StockDisposal> StockDisposalCreatedByNavigations { get; set; } = new List<StockDisposal>();

    public virtual ICollection<StockDisposal> StockDisposalReviewedByNavigations { get; set; } = new List<StockDisposal>();

    public virtual ICollection<StockReceipt> StockReceiptCancelledByNavigations { get; set; } = new List<StockReceipt>();

    public virtual ICollection<StockReceipt> StockReceiptCreatedByNavigations { get; set; } = new List<StockReceipt>();

    public virtual ICollection<StockReceipt> StockReceiptUpdatedByNavigations { get; set; } = new List<StockReceipt>();

    public virtual StudentProfile? StudentProfile { get; set; }

    public virtual ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();

    public virtual ICollection<VerificationCode> VerificationCodes { get; set; } = new List<VerificationCode>();
}
