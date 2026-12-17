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
    }
}
