using Microsoft.EntityFrameworkCore;
using HomeStudio.Api.Data.Entities;

namespace HomeStudio.Api.Data;

public class AppDbContext : DbContext
{
    public DbSet<User> Users { get; set; }
    public DbSet<Project> Projects { get; set; }
    public DbSet<Card> Cards { get; set; }
    public DbSet<WikiPage> WikiPages { get; set; }
    public DbSet<CardWikiLink> CardWikiLinks { get; set; }
    public DbSet<SpendCategory> SpendCategories { get; set; }
    public DbSet<Shop> Shops { get; set; }
    public DbSet<Item> Items { get; set; }
    public DbSet<Purchase> Purchases { get; set; }
    public DbSet<PurchaseLine> PurchaseLines { get; set; }

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(80);
            e.Property(p => p.Colour).HasMaxLength(9);
            e.Property(p => p.SharedKey).HasMaxLength(20);
            e.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(p => new { p.UserId, p.Space });
        });

        modelBuilder.Entity<Card>(e =>
        {
            e.Property(c => c.Title).HasMaxLength(300);
            e.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            // Archiving a project keeps its cards; deleting one leaves them without a project.
            e.HasOne(c => c.Project).WithMany().HasForeignKey(c => c.ProjectId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(c => c.AssigneeId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(c => new { c.UserId, c.Space, c.Column });
        });

        modelBuilder.Entity<WikiPage>(e =>
        {
            e.Property(p => p.Title).HasMaxLength(200);
            e.Property(p => p.Template).HasMaxLength(40);
            e.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            // A page with sub-pages can't be deleted; the API checks this first.
            e.HasOne<WikiPage>().WithMany().HasForeignKey(p => p.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(p => new { p.UserId, p.Space });
        });

        modelBuilder.Entity<CardWikiLink>(e =>
        {
            e.HasKey(l => new { l.CardId, l.WikiPageId });
            e.HasOne<Card>().WithMany().HasForeignKey(l => l.CardId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<WikiPage>().WithMany().HasForeignKey(l => l.WikiPageId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => l.WikiPageId);
        });

        // Spending: shared by the family. Money keeps 4 decimals on unit prices so 3 for R40 stays R40.
        modelBuilder.Entity<SpendCategory>(e =>
        {
            e.Property(c => c.Name).HasMaxLength(60);
            // A primary with subs under it can't be deleted; nothing deletes categories yet.
            e.HasOne<SpendCategory>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => c.ParentId);
        });

        modelBuilder.Entity<Shop>(e =>
        {
            e.Property(s => s.Name).HasMaxLength(120);
            e.HasIndex(s => s.Name);
        });

        modelBuilder.Entity<Item>(e =>
        {
            e.Property(i => i.Name).HasMaxLength(120);
            e.Property(i => i.LastUnitPrice).HasPrecision(12, 4);
            e.HasOne<SpendCategory>().WithMany().HasForeignKey(i => i.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shop>().WithMany().HasForeignKey(i => i.LastShopId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(i => i.Name);
        });

        modelBuilder.Entity<Purchase>(e =>
        {
            e.Property(p => p.Note).HasMaxLength(300);
            e.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.Shop).WithMany().HasForeignKey(p => p.ShopId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(p => p.Lines).WithOne().HasForeignKey(l => l.PurchaseId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(p => p.Date);
        });

        modelBuilder.Entity<PurchaseLine>(e =>
        {
            e.Property(l => l.Qty).HasPrecision(10, 3);
            e.Property(l => l.UnitPrice).HasPrecision(12, 4);
            e.HasOne(l => l.Item).WithMany().HasForeignKey(l => l.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(l => l.PurchaseId);
            e.HasIndex(l => l.ItemId);
        });
    }
}
