using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Data;

public class AppDbContext : DbContext
{
    private readonly ITenantProvider _tenant;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantProvider tenant)
        : base(options)
    {
        _tenant = tenant;
    }

    // ─── SaaS tables ──────────────────────────────────────
    public DbSet<Tenant> Tenants { get; set; } = null!;
    public DbSet<Role> Roles { get; set; } = null!;
    public DbSet<Permission> Permissions { get; set; } = null!;
    public DbSet<RolePermission> RolePermissions { get; set; } = null!;

    // ─── Existing tables ──────────────────────────────────
    public DbSet<User> Users { get; set; }
    public DbSet<Lead> Leads { get; set; }
    public DbSet<LookupOption> LookupOptions => Set<LookupOption>();
    public DbSet<ActivityEvent> ActivityEvents => Set<ActivityEvent>();
    public DbSet<ActivityRead> ActivityReads => Set<ActivityRead>();
    public DbSet<Deal> Deals => Set<Deal>();
    public DbSet<Notification> Notifications { get; set; } = null!;
    public DbSet<Project> Projects { get; set; } = null!;
    public DbSet<ProjectImage> ProjectImages { get; set; } = null!;
    public DbSet<ProjectAmenity> ProjectAmenities { get; set; } = null!;
    public DbSet<ProjectDocument> ProjectDocuments { get; set; } = null!;
    public DbSet<Property> Properties { get; set; } = null!;
    public DbSet<PropertyImage> PropertyImages { get; set; } = null!;
    public DbSet<FollowUp> FollowUps => Set<FollowUp>();
    public DbSet<Plan> Plans { get; set; } = null!;
    public DbSet<DealProject> DealProjects { get; set; } = null!;
    public DbSet<DealProperty> DealProperties { get; set; } = null!;
    public DbSet<Quotation> Quotations { get; set; } = null!;
    public DbSet<QuotationItem> QuotationItems { get; set; } = null!;
    public DbSet<Invoice> Invoices { get; set; } = null!;
    public DbSet<InvoiceItem> InvoiceItems { get; set; } = null!;
    public DbSet<Payment> Payments { get; set; } = null!;
    public DbSet<NumberSequence> NumberSequences { get; set; } = null!;
    public DbSet<TenantIntegrationConfig> TenantIntegrationConfigs => Set<TenantIntegrationConfig>();
    public DbSet<IntegrationInboundLog> IntegrationInboundLogs => Set<IntegrationInboundLog>();
    public DbSet<AttendancePunch> AttendancePunches => Set<AttendancePunch>();
    public DbSet<Geofence> Geofences => Set<Geofence>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<MarketingCampaign> MarketingCampaigns => Set<MarketingCampaign>();
    public DbSet<MarketingTemplate> MarketingTemplates => Set<MarketingTemplate>();
    public DbSet<AdAccount> AdAccounts => Set<AdAccount>();
    public DbSet<AdItem> AdItems => Set<AdItem>();
    public DbSet<AdMetricLog> AdMetricLogs => Set<AdMetricLog>();
    public DbSet<MarketingTemplateMedia> MarketingTemplateMedias => Set<MarketingTemplateMedia>();
    public DbSet<MarketingBroadcastJob> MarketingBroadcastJobs => Set<MarketingBroadcastJob>();
    public DbSet<MarketingBroadcastLog> MarketingBroadcastLogs => Set<MarketingBroadcastLog>();
    public DbSet<OfficeShiftSetting> OfficeShiftSettings { get; set; } = null!;
    public DbSet<SiteVisit> SiteVisits => Set<SiteVisit>();
    public DbSet<CallLog> CallLogs { get; set; } = null!;
    public DbSet<ShiftBreak> ShiftBreaks => Set<ShiftBreak>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ═══════════════════════════════════════════════════
        //  SaaS: Tenant / Role / Permission
        // ═══════════════════════════════════════════════════

        modelBuilder.Entity<Tenant>(b =>
        {
            b.HasIndex(t => t.Subdomain).IsUnique();
            b.Property(t => t.Subdomain).HasMaxLength(100).IsRequired();
            b.Property(t => t.Name).HasMaxLength(100).IsRequired();
        });

        modelBuilder.Entity<Role>(b =>
        {
            b.HasIndex(r => new { r.TenantId, r.Name }).IsUnique();
            b.HasOne(r => r.Tenant)
            .WithMany()
            .HasForeignKey(r => r.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Permission>(b =>
        {
            b.HasIndex(p => p.Key).IsUnique();
            b.Property(p => p.Key).HasMaxLength(100).IsRequired();
        });

        modelBuilder.Entity<RolePermission>(b =>
        {
            b.HasKey(rp => new { rp.RoleId, rp.PermissionId });
            b.HasOne(rp => rp.Role)
             .WithMany(r => r.Permissions)
             .HasForeignKey(rp => rp.RoleId)
             .OnDelete(DeleteBehavior.Cascade);
            b.HasOne(rp => rp.Permission)
             .WithMany(p => p.Roles)
             .HasForeignKey(rp => rp.PermissionId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // ═══════════════════════════════════════════════════
        //  User (now tenant-scoped)
        // ═══════════════════════════════════════════════════

        modelBuilder.Entity<User>(b =>
        {
            b.HasIndex(u => new { u.TenantId, u.Username }).IsUnique();
            b.HasIndex(u => new { u.TenantId, u.Email }).IsUnique();

            b.HasOne(u => u.Tenant)
             .WithMany()
             .HasForeignKey(u => u.TenantId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(u => u.Role)
             .WithMany()
             .HasForeignKey(u => u.RoleId)
             .OnDelete(DeleteBehavior.Restrict);
            
            b.HasOne(u => u.ReportsTo)
            .WithMany()
            .HasForeignKey(u => u.ReportsToUserId)
            .OnDelete(DeleteBehavior.NoAction); 

            b.HasIndex(u => u.ReportsToUserId);
        });

        // ═══════════════════════════════════════════════════
        //  Seed permissions (global, tenant-independent)
        // ═══════════════════════════════════════════════════

        modelBuilder.Entity<Permission>().HasData(
            new Permission { Id = 1, Key = "leads.view",      Description = "View leads" },
            new Permission { Id = 2, Key = "leads.create",    Description = "Create leads" },
            new Permission { Id = 3, Key = "leads.delete",    Description = "Delete leads" },
            new Permission { Id = 4, Key = "deals.view",      Description = "View deals" },
            new Permission { Id = 5, Key = "deals.manage",    Description = "Manage deals" },
            new Permission { Id = 6, Key = "projects.view",   Description = "View projects" },
            new Permission { Id = 7, Key = "projects.manage", Description = "Manage projects" },
            new Permission { Id = 8, Key = "users.manage",    Description = "Manage users" },
            new Permission { Id = 9, Key = "settings.manage", Description = "Manage settings" },
            new Permission { Id = 10, Key = "leads.assign",   Description = "Assign leads to team" },
            new Permission { Id = 11, Key = "deals.approve",  Description = "Approve deals" },
            new Permission { Id = 12, Key = "reports.view",   Description = "View reports" },
            new Permission { Id = 13, Key = "financial.view",     Description = "View quotations, invoices, payments" },
            new Permission { Id = 14, Key = "financial.manage",   Description = "Create/edit quotations & invoices" },
            new Permission { Id = 15, Key = "financial.approve",  Description = "Approve/reject quotations & invoices" },
            new Permission { Id = 16, Key = "quotations.view",    Description = "View quotations" },
            new Permission { Id = 17, Key = "quotations.manage",  Description = "Create/edit/delete quotations" },
            new Permission { Id = 18, Key = "quotations.approve", Description = "Approve/reject quotations"},
            new Permission { Id = 19, Key = "ads.view",   Description = "View ads and performance" },
            new Permission { Id = 20, Key = "ads.manage", Description = "Manage ad accounts, ads, and spend logs" }
            );

        // ═══════════════════════════════════════════════════
    //  FINANCIAL MODULE
    // ═══════════════════════════════════════════════════

    modelBuilder.Entity<Quotation>(b =>
    {
        b.HasIndex(q => new { q.TenantId, q.QuotationNumber }).IsUnique();
        b.HasIndex(q => q.DealId);
        b.HasIndex(q => q.Status);
        b.HasIndex(q => q.ApprovalStatus);

        b.HasOne(q => q.Deal)
        .WithMany()
        .HasForeignKey(q => q.DealId)
        .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(q => q.Items)
        .WithOne(i => i.Quotation)
        .HasForeignKey(i => i.QuotationId)
        .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QuotationItem>(b =>
        {
            b.HasIndex(i => new { i.QuotationId, i.SortOrder });
        });

    modelBuilder.Entity<Invoice>(b =>
    {
        b.HasIndex(i => new { i.TenantId, i.InvoiceNumber }).IsUnique();
        b.HasIndex(i => i.DealId);
        b.HasIndex(i => i.QuotationId);
        b.HasIndex(i => i.Status);
        b.HasIndex(i => i.ApprovalStatus);
        b.HasIndex(i => i.DueDate);

        // Deal optional (nullable)
        b.HasOne(i => i.Deal)
            .WithMany()
            .HasForeignKey(i => i.DealId)
            .OnDelete(DeleteBehavior.SetNull);

        b.HasOne(i => i.Quotation)
            .WithMany()
            .HasForeignKey(i => i.QuotationId)
            .OnDelete(DeleteBehavior.SetNull);

        b.HasMany(i => i.Items)
            .WithOne(x => x.Invoice)
            .HasForeignKey(x => x.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasMany(i => i.Payments)
            .WithOne(p => p.Invoice)
            .HasForeignKey(p => p.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
    });

        modelBuilder.Entity<InvoiceItem>(b =>
        {
            b.HasIndex(i => new { i.InvoiceId, i.SortOrder });
        });

        modelBuilder.Entity<Payment>(b =>
        {
            b.HasIndex(p => new { p.TenantId, p.ReceiptNumber }).IsUnique();
            b.HasIndex(p => p.InvoiceId);
            b.HasIndex(p => p.PaymentDate);
        });

        modelBuilder.Entity<NumberSequence>(b =>
        {
            b.HasIndex(n => new { n.TenantId, n.SequenceType, n.Year }).IsUnique();
        });

        // ═══════ Global query filters ═══════
        modelBuilder.Entity<Quotation>()
            .HasQueryFilter(q => !_tenant.HasTenant || q.TenantId == _tenant.TenantId);
        modelBuilder.Entity<Invoice>()
            .HasQueryFilter(i => !_tenant.HasTenant || i.TenantId == _tenant.TenantId);
        modelBuilder.Entity<Payment>()
            .HasQueryFilter(p => !_tenant.HasTenant || p.TenantId == _tenant.TenantId);
        modelBuilder.Entity<NumberSequence>()
            .HasQueryFilter(n => !_tenant.HasTenant || n.TenantId == _tenant.TenantId);

        // ═══════════════════════════════════════════════════
        //  Existing indexes / relations (unchanged)
        // ═══════════════════════════════════════════════════

        modelBuilder.Entity<LookupOption>()
            .HasIndex(x => new { x.TenantId, x.Category, x.Value })
            .IsUnique();

        modelBuilder.Entity<ActivityEvent>()
            .HasIndex(e => e.CreatedUtc);

        modelBuilder.Entity<ActivityRead>()
            .HasIndex(r => new { r.TenantId, r.UserName })
            .IsUnique();

        modelBuilder.Entity<Deal>(b =>
        {
            b.HasOne(d => d.Lead)
            .WithMany()
            .HasForeignKey(d => d.LeadId)
            .OnDelete(DeleteBehavior.SetNull);

            b.HasIndex(d => d.Stage);
            b.HasIndex(d => d.Status);
            b.HasIndex(d => d.OwnerUserName);

            b.HasIndex(d => d.ApprovalStatus);
            b.Property(d => d.ApprovalStatus).HasMaxLength(20);

            b.HasMany(d => d.DealProjects)
            .WithOne(dp => dp.Deal)
            .HasForeignKey(dp => dp.DealId)
            .OnDelete(DeleteBehavior.Cascade);

            b.HasMany(d => d.DealProperties)
            .WithOne(dp => dp.Deal)
            .HasForeignKey(dp => dp.DealId)
            .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DealProject>(b =>
        {
            b.HasIndex(dp => new { dp.DealId, dp.ProjectId }).IsUnique();
            b.HasOne(dp => dp.Project)
            .WithMany()
            .HasForeignKey(dp => dp.ProjectId)
            .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DealProperty>(b =>
        {
            b.HasIndex(dp => new { dp.DealId, dp.PropertyId }).IsUnique();
            b.HasOne(dp => dp.Property)
            .WithMany()
            .HasForeignKey(dp => dp.PropertyId)
            .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Notification>(b =>
        {
            b.HasIndex(n => new { n.TenantId, n.UserName, n.IsRead, n.CreatedUtc });
            b.HasIndex(n => n.DedupeKey).IsUnique().HasFilter("[DedupeKey] IS NOT NULL");
            b.Property(n => n.Category).HasConversion<int>();
            b.Property(n => n.Type).HasConversion<int>();
        });

        modelBuilder.Entity<Project>(b =>
        {
            b.HasIndex(p => p.Name);
            b.HasIndex(p => p.City);
            b.HasIndex(p => p.Status);
            b.HasIndex(p => p.IsActive);
            b.HasIndex(p => new { p.IsActive, p.CreatedAt });

            b.HasMany(p => p.Images).WithOne(i => i.Project)
             .HasForeignKey(i => i.ProjectId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(p => p.Amenities).WithOne(a => a.Project)
             .HasForeignKey(a => a.ProjectId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(p => p.Documents).WithOne(d => d.Project)
             .HasForeignKey(d => d.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectImage>(b =>
        {
            b.HasIndex(i => new { i.ProjectId, i.DisplayOrder });
            b.HasIndex(i => new { i.ProjectId, i.IsHero });
        });

        modelBuilder.Entity<ProjectAmenity>(b =>
            b.HasIndex(a => new { a.ProjectId, a.DisplayOrder }));
        modelBuilder.Entity<ProjectDocument>(b =>
            b.HasIndex(d => d.ProjectId));

        modelBuilder.Entity<Property>(b =>
        {
            b.HasIndex(p => p.UnitNumber);
            b.HasIndex(p => p.Status);
            b.HasIndex(p => p.City);
            b.HasIndex(p => p.ProjectId);
            b.HasIndex(p => new { p.IsActive, p.Status });
            b.HasIndex(p => new { p.IsActive, p.CreatedAt });
            b.Property(p => p.TotalPrice)
            .HasPrecision(18, 2);
            b.Property(e => e.PricePerSqft).HasPrecision(18, 2);
            b.Property(e => e.SuperBuiltUpArea).HasPrecision(18, 2);
            b.HasIndex(p => new { p.ProjectId, p.UnitNumber })
             .IsUnique()
             .HasFilter("[ProjectId] IS NOT NULL");
            
            b.HasOne(p => p.Project).WithMany()
             .HasForeignKey(p => p.ProjectId).OnDelete(DeleteBehavior.SetNull);

            b.HasMany(p => p.Images).WithOne(i => i.Property)
             .HasForeignKey(i => i.PropertyId).OnDelete(DeleteBehavior.Cascade);

        });

        modelBuilder.Entity<PropertyImage>(b =>
        {
            b.HasIndex(i => new { i.PropertyId, i.DisplayOrder });
            b.HasIndex(i => new { i.PropertyId, i.IsHero });
        });

        modelBuilder.Entity<Lead>(b =>
        {
          b.HasOne(l => l.CampaignEntity).WithMany()
              .HasForeignKey(l => l.CampaignId).OnDelete(DeleteBehavior.SetNull);

            b.HasIndex(l => l.ProjectId).HasFilter("[ProjectId] IS NOT NULL");
            b.HasMany(l => l.PropertiesBooked).WithMany();
        });

        modelBuilder.Entity<FollowUp>(e =>
        {
            e.HasOne(f => f.Lead).WithMany()
             .HasForeignKey(f => f.LeadId).OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(f => f.LeadId)
             .IsUnique()
             .HasFilter("[Status] = 'Pending'")
             .HasDatabaseName("UX_FollowUps_Lead_Pending");

            e.HasIndex(f => new { f.Status, f.DueDate });
        });

        // ═══════════════════════════════════════════════════
        //  GLOBAL QUERY FILTERS  (SaaS isolation)
        //  NOTE: when tenant not resolved yet (login page),
        //        HasTenant == false → filter bypass → so that
        //        authentication lookup works.
        // ═══════════════════════════════════════════════════

        modelBuilder.Entity<User>()
            .HasQueryFilter(u => !_tenant.HasTenant || u.TenantId == _tenant.TenantId);

        modelBuilder.Entity<Lead>()
            .HasQueryFilter(l => !_tenant.HasTenant || l.TenantId == _tenant.TenantId);

        modelBuilder.Entity<Deal>()
            .HasQueryFilter(d => !_tenant.HasTenant || d.TenantId == _tenant.TenantId);

        modelBuilder.Entity<Project>()
            .HasQueryFilter(p => !_tenant.HasTenant || p.TenantId == _tenant.TenantId);

        modelBuilder.Entity<Property>()
            .HasQueryFilter(p => !_tenant.HasTenant || p.TenantId == _tenant.TenantId);

        modelBuilder.Entity<FollowUp>()
            .HasQueryFilter(f => !_tenant.HasTenant || f.TenantId == _tenant.TenantId);

        modelBuilder.Entity<Notification>()
            .HasQueryFilter(n => !_tenant.HasTenant || n.TenantId == _tenant.TenantId);

        modelBuilder.Entity<ActivityEvent>()
            .HasQueryFilter(e => !_tenant.HasTenant || e.TenantId == _tenant.TenantId);

        modelBuilder.Entity<ActivityRead>()
            .HasQueryFilter(a => !_tenant.HasTenant || a.TenantId == _tenant.TenantId);

        modelBuilder.Entity<LookupOption>()
            .HasQueryFilter(o => !_tenant.HasTenant || o.TenantId == _tenant.TenantId);
        
        modelBuilder.Entity<Role>().HasQueryFilter(e => e.TenantId == _tenant.TenantId);

        // Plan
        modelBuilder.Entity<Plan>(b =>
        {
            b.HasIndex(p => p.Name).IsUnique();
            b.Property(p => p.Price).HasPrecision(18, 2);
        });

        // Plan seed
        modelBuilder.Entity<Plan>().HasData(
            new Plan { Id = 1, Name = "Trial",    Description = "14-day free trial",       Price = 0,    MaxUsers = 2,   MaxLeads = 50,     SortOrder = 1, IsActive = true, CreatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new Plan { Id = 2, Name = "Standard", Description = "For small teams",          Price = 999,  MaxUsers = 5,   MaxLeads = 500,    SortOrder = 2, IsActive = true, CreatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new Plan { Id = 3, Name = "Pro",      Description = "For growing businesses",   Price = 2999, MaxUsers = 20,  MaxLeads = 5000,   SortOrder = 3, IsActive = true, CreatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new Plan { Id = 4, Name = "Premium",  Description = "Unlimited everything",     Price = 9999, MaxUsers = 100, MaxLeads = 999999, SortOrder = 4, IsActive = true, CreatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
        );

        // Tenant → Plan FK
        modelBuilder.Entity<Tenant>()
            .HasOne(t => t.Plan)
            .WithMany()
            .HasForeignKey(t => t.PlanId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<IntegrationInboundLog>(b =>
        {
            b.HasOne(x => x.CreatedLead)
            .WithMany()
            .HasForeignKey(x => x.CreatedLeadId)
            .OnDelete(DeleteBehavior.SetNull);
        });    
        
        modelBuilder.Entity<AttendancePunch>()
            .HasQueryFilter(e => !_tenant.HasTenant || e.TenantId == _tenant.TenantId);

        // 3. Relationships & index configuration
        modelBuilder.Entity<AttendancePunch>(entity =>
        {
            entity.Property(e => e.Latitude).HasPrecision(9, 6);
             entity.Property(e => e.Longitude).HasPrecision(9, 6);
            entity.ToTable("AttendancePunches");

            entity.HasIndex(e => new { e.TenantId, e.UserId, e.PunchedAtUtc })
                .HasDatabaseName("IX_AttendancePunches_Tenant_User_Time");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MarketingCampaign>(b =>
        {
            b.HasIndex(c => c.WebhookToken).IsUnique();
            b.HasIndex(c => new { c.TenantId, c.Status });
            b.Property(c => c.Budget).HasPrecision(18, 2);

            b.HasOne(c => c.ProjectEntity)
            .WithMany()
            .HasForeignKey(c => c.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<MarketingTemplate>(b =>
        {
            b.HasIndex(t => new { t.TenantId, t.Channel, t.IsActive });
        });

        modelBuilder.Entity<MarketingCampaign>()
            .HasQueryFilter(c => !_tenant.HasTenant || c.TenantId == _tenant.TenantId);

        modelBuilder.Entity<MarketingTemplate>()
            .HasQueryFilter(t => !_tenant.HasTenant || t.TenantId == _tenant.TenantId);


        modelBuilder.Entity<AdAccount>(b =>
        {
            b.HasIndex(a => new { a.TenantId, a.Platform, a.IsActive });
            b.Property(a => a.AccountName).HasMaxLength(120).IsRequired();
        });

        modelBuilder.Entity<AdItem>(b =>
        {
            b.HasIndex(a => new { a.TenantId, a.Status });
            b.HasIndex(a => new { a.TenantId, a.ExternalAdId });
            b.Property(a => a.DailyBudget).HasPrecision(18, 2);
            b.Property(a => a.TotalSpend).HasPrecision(18, 2);

            b.HasOne(a => a.AdAccount)
            .WithMany(acc => acc.Ads)
            .HasForeignKey(a => a.AdAccountId)
            .OnDelete(DeleteBehavior.SetNull);

            b.HasOne(a => a.Project)
            .WithMany()
            .HasForeignKey(a => a.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AdAccount>()
            .HasQueryFilter(a => !_tenant.HasTenant || a.TenantId == _tenant.TenantId);

        modelBuilder.Entity<AdItem>()
            .HasQueryFilter(a => !_tenant.HasTenant || a.TenantId == _tenant.TenantId); 

        modelBuilder.Entity<AdAccount>(b =>
        {
            b.HasIndex(a => a.WebhookToken).IsUnique();
            b.HasIndex(a => new { a.TenantId, a.Platform, a.IsActive });
        });

        modelBuilder.Entity<AdMetricLog>(b =>
        {
            b.HasIndex(m => new { m.TenantId, m.AdItemId, m.MetricDate }).IsUnique();
            b.Property(m => m.Spend).HasPrecision(18, 2);

            b.HasOne(m => m.AdItem)
            .WithMany()
            .HasForeignKey(m => m.AdItemId)
            .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AdMetricLog>()
            .HasQueryFilter(m => !_tenant.HasTenant || m.TenantId == _tenant.TenantId); 

        modelBuilder.Entity<MarketingTemplateMedia>(b =>
        {
            b.HasIndex(m => new { m.TenantId, m.MarketingTemplateId });
            b.Property(m => m.MediaKind).HasMaxLength(24);
            b.Property(m => m.FileName).HasMaxLength(255);
            b.Property(m => m.RelativeUrl).HasMaxLength(500);
        });

        modelBuilder.Entity<MarketingBroadcastJob>(b =>
        {
            b.HasIndex(j => new { j.TenantId, j.Status, j.Id });
            b.Property(j => j.Channel).HasMaxLength(32);
            b.Property(j => j.Status).HasMaxLength(32);
            b.Property(j => j.TemplateName).HasMaxLength(160);
        });

        modelBuilder.Entity<MarketingBroadcastLog>(b =>
        {
            b.HasIndex(l => new { l.JobId, l.DeliveryStatus, l.Id });
            b.HasIndex(l => new { l.TenantId, l.LeadId });
            b.Property(l => l.DeliveryStatus).HasMaxLength(24);
            b.Property(l => l.RecipientAddress).HasMaxLength(180);
            b.Property(l => l.LeadName).HasMaxLength(160);
        });
        modelBuilder.Entity<MarketingTemplateMedia>(b =>
        {
            b.HasIndex(m => new { m.TenantId, m.MarketingTemplateId });
            b.Property(m => m.MediaKind).HasMaxLength(24);
            b.Property(m => m.FileName).HasMaxLength(255);
            b.Property(m => m.RelativeUrl).HasMaxLength(500);
        });

        modelBuilder.Entity<MarketingBroadcastJob>(b =>
        {
            b.HasIndex(j => new { j.TenantId, j.Status, j.Id });
            b.Property(j => j.Channel).HasMaxLength(32);
            b.Property(j => j.Status).HasMaxLength(32);
            b.Property(j => j.TemplateName).HasMaxLength(160);
        });

        modelBuilder.Entity<MarketingBroadcastLog>(b =>
        {
            b.HasIndex(l => new { l.JobId, l.DeliveryStatus, l.Id });
            b.HasIndex(l => new { l.TenantId, l.LeadId });
            b.Property(l => l.DeliveryStatus).HasMaxLength(24);
            b.Property(l => l.RecipientAddress).HasMaxLength(180);
            b.Property(l => l.LeadName).HasMaxLength(160);
        });
        

        modelBuilder.Entity<MarketingTemplateMedia>()
            .HasQueryFilter(m => !_tenant.HasTenant || m.TenantId == _tenant.TenantId);

        modelBuilder.Entity<MarketingBroadcastJob>()
            .HasQueryFilter(j => !_tenant.HasTenant || j.TenantId == _tenant.TenantId);

        modelBuilder.Entity<MarketingBroadcastLog>()
            .HasQueryFilter(l => !_tenant.HasTenant || l.TenantId == _tenant.TenantId);

        modelBuilder.Entity<MarketingTemplateMedia>()
            .HasQueryFilter(m => !_tenant.HasTenant || m.TenantId == _tenant.TenantId);

        modelBuilder.Entity<MarketingBroadcastJob>()
            .HasQueryFilter(j => !_tenant.HasTenant || j.TenantId == _tenant.TenantId);

        modelBuilder.Entity<MarketingBroadcastLog>()
            .HasQueryFilter(l => !_tenant.HasTenant || l.TenantId == _tenant.TenantId); 
                
         modelBuilder.Entity<SiteVisit>()
            .HasQueryFilter(v => !_tenant.HasTenant || v.TenantId == _tenant.TenantId);

        modelBuilder.Entity<SiteVisit>(entity =>
        {
            entity.ToTable("SiteVisits");

            entity.Property(v => v.Latitude).HasPrecision(9, 6);
            entity.Property(v => v.Longitude).HasPrecision(9, 6);
            entity.Property(v => v.AccuracyMeters).HasPrecision(8, 2);

            entity.HasIndex(v => new { v.TenantId, v.UserId, v.ScheduledAtUtc })
                .HasDatabaseName("IX_SiteVisits_Tenant_User_ScheduledAtUtc");

            entity.HasIndex(v => new { v.TenantId, v.Status })
                .HasDatabaseName("IX_SiteVisits_Tenant_Status");

            entity.HasOne(v => v.Tenant)
                .WithMany()
                .HasForeignKey(v => v.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(v => v.User)
                .WithMany()
                .HasForeignKey(v => v.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(v => v.Lead)
                .WithMany()
                .HasForeignKey(v => v.LeadId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(v => v.Project)
                .WithMany()
                .HasForeignKey(v => v.ProjectId)
                .OnDelete(DeleteBehavior.SetNull);
        });       
            modelBuilder.Entity<CallLog>(entity =>
            {
                entity.HasIndex(e => new { e.TenantId, e.LeadId, e.StartedAtUtc });
                entity.HasIndex(e => new { e.TenantId, e.StartedAtUtc });

                entity.HasOne(e => e.Lead)
                    .WithMany()
                    .HasForeignKey(e => e.LeadId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
        
        foreach (var t in new[] { typeof(Project), typeof(Property) })
        {
            modelBuilder.Entity(t).Property("Latitude").HasPrecision(9, 6);
            modelBuilder.Entity(t).Property("Longitude").HasPrecision(9, 6);
        }
        modelBuilder.Entity<SiteVisit>().Property(x => x.DestinationLat).HasPrecision(9, 6);
        modelBuilder.Entity<SiteVisit>().Property(x => x.DestinationLng).HasPrecision(9, 6);
    }

    // ═══════════════════════════════════════════════════════
    //  Auto-stamp TenantId on INSERT
    // ═══════════════════════════════════════════════════════

    public override int SaveChanges()
    {
        StampTenant();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        StampTenant();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void StampTenant()
    {
        if (!_tenant.HasTenant) return;

        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == 0)
                entry.Entity.TenantId = _tenant.TenantId;
        }
        
    }
public async Task SyncRolePermissionsWithTemplatesAsync()
{
    // Key → Permission
    var allPerms = await Permissions.ToListAsync();
    var permByKey = allPerms
        .GroupBy(p => p.Key)
        .ToDictionary(g => g.Key, g => g.First());

    var roles = await Roles
        .Include(r => r.Permissions)
        .ThenInclude(rp => rp.Permission)
        .ToListAsync();

    foreach (var role in roles)
    {
        if (!RoleTemplates.Templates.TryGetValue(role.Name, out var template))
            continue;

        var desiredKeys = template.Permissions.ToHashSet();
        var currentKeys = role.Permissions
            .Where(rp => rp.Permission != null)
            .Select(rp => rp.Permission.Key)
            .ToHashSet();

        foreach (var key in desiredKeys.Except(currentKeys))
        {
            if (!permByKey.TryGetValue(key, out var permEntity))
                continue;
            role.Permissions.Add(new RolePermission
            {
                RoleId = role.Id,
                PermissionId = permEntity.Id
            });
        }
    }

    await SaveChangesAsync();
}


}