using Microsoft.EntityFrameworkCore;
using HomeStudio.Api.Data.Entities;

namespace HomeStudio.Api.Data;

public class AppDbContext : DbContext
{
    public DbSet<User> Users { get; set; }
    public DbSet<Project> Projects { get; set; }
    public DbSet<Card> Cards { get; set; }

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(80);
            e.Property(p => p.Colour).HasMaxLength(9);
            e.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(p => new { p.UserId, p.Space });
        });

        modelBuilder.Entity<Card>(e =>
        {
            e.Property(c => c.Title).HasMaxLength(300);
            e.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            // Archiving a project keeps its cards; deleting one leaves them without a project.
            e.HasOne(c => c.Project).WithMany().HasForeignKey(c => c.ProjectId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(c => new { c.UserId, c.Space, c.Column });
        });
    }
}
