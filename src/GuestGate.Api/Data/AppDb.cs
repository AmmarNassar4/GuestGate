using GuestGate.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
namespace GuestGate.Api.Data
{
    public class AppDb : DbContext
    {
        public AppDb(DbContextOptions<AppDb> options) : base(options) { }
        public DbSet<Template> Templates => Set<Template>();
        public DbSet<Guest> Guests => Set<Guest>();
        public DbSet<KioskSession> KioskSessions => Set<KioskSession>();
        public DbSet<ConsentRequest> ConsentRequests => Set<ConsentRequest>();
        public DbSet<ConsentPdfTemplate> ConsentPdfTemplates => Set<ConsentPdfTemplate>();

        // Every DateTime in this app is stored as UTC, but datetime2 round-trips with
        // Kind=Unspecified, which System.Text.Json serializes without the 'Z' suffix —
        // browsers then parse it as LOCAL time and expiry checks drift by the timezone
        // offset. Stamping Kind=Utc on materialization keeps the 'Z' on the wire.
        private sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
        {
            public UtcDateTimeConverter() : base(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc)) { }
        }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        }
        protected override void OnModelCreating(ModelBuilder b)
        {
            b.Entity<Template>().HasKey(t => t.Id);
            b.Entity<KioskSession>().HasIndex(x => x.EditToken).IsUnique();
            b.Entity<KioskSession>().HasIndex(x => new { x.Kid, x.Status });
            b.Entity<KioskSession>().HasIndex(x => new { x.Status, x.ExpiresAt });
            b.Entity<ConsentRequest>().HasIndex(x => new { x.Kid, x.Status });
            b.Entity<ConsentRequest>().HasIndex(x => new { x.Status, x.CreatedAt });
            b.Entity<ConsentRequest>().Property(x => x.GuestName).HasMaxLength(200);
            b.Entity<ConsentRequest>().Property(x => x.IdentityNumber).HasMaxLength(80);
            b.Entity<ConsentRequest>().Property(x => x.CheckInTime).HasMaxLength(50);
            b.Entity<ConsentRequest>().Property(x => x.Language).HasMaxLength(5);
            b.Entity<ConsentRequest>().Property(x => x.Kind).HasMaxLength(20);
            b.Entity<ConsentPdfTemplate>().Property(x => x.Name).HasMaxLength(200);
            b.Entity<ConsentPdfTemplate>().Property(x => x.FileName).HasMaxLength(260);
            b.Entity<ConsentRequest>().Property(x => x.Status)
                .HasMaxLength(20)
                .HasConversion(
                    v => v.ToString().ToLowerInvariant(),
                    v => Enum.Parse<ConsentStatus>(v, true));
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            ApplyAuditTimestamps();
            return await base.SaveChangesAsync(cancellationToken);
        }

        private void ApplyAuditTimestamps()
        {
            var now = DateTime.UtcNow;
            foreach (var e in ChangeTracker.Entries())
            {
                if (e.State == EntityState.Added || e.State == EntityState.Modified)
                {
                    switch (e.Entity)
                    {
                        case Template t:
                            if (e.State == EntityState.Added && t.CreatedAt == default) t.CreatedAt = now;
                            t.UpdatedAt = now;
                            break;
                        case Guest g:
                            if (e.State == EntityState.Added && g.CreatedAt == default) g.CreatedAt = now;
                            g.UpdatedAt = now;
                            break;
                        case KioskSession ks:
                            if (e.State == EntityState.Added && ks.CreatedAt == default) ks.CreatedAt = now;
                            ks.UpdatedAt = now;
                            break;
                        case ConsentRequest cr:
                            if (e.State == EntityState.Added && cr.CreatedAt == default) cr.CreatedAt = now;
                            cr.UpdatedAt = now;
                            break;
                        case ConsentPdfTemplate pt:
                            if (e.State == EntityState.Added && pt.CreatedAt == default) pt.CreatedAt = now;
                            pt.UpdatedAt = now;
                            break;
                    }
                }
            }
        }
    }
}
