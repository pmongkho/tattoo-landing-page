using dotnet_server._Models;
using dotnet_server._Models.Square;
using dotnet_server._Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace dotnet_server._Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Consultation> Consultations => Set<Consultation>();
    public DbSet<BookingDeposit> BookingDeposits => Set<BookingDeposit>();
    public DbSet<SquareWebhookEvent> SquareWebhookEvents => Set<SquareWebhookEvent>();

    public DbSet<InstagramMedia> InstagramMedia => Set<InstagramMedia>();
    public DbSet<InstagramCredential> InstagramCredentials => Set<InstagramCredential>();
    public DbSet<InstagramProfile> InstagramProfiles => Set<InstagramProfile>();
    public DbSet<TattooPortfolioImage> TattooPortfolioImages => Set<TattooPortfolioImage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<InstagramMedia>(entity =>
        {
            entity.Property(x => x.Id).HasMaxLength(100);
            entity.Property(x => x.CoverContentType).HasMaxLength(40);
        });
        builder.Entity<InstagramCredential>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.SeedToken).IsRequired();
            entity.Property(x => x.AccessToken).IsRequired();
        });
        builder.Entity<InstagramProfile>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Image).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(80);
        });
        builder.Entity<TattooPortfolioImage>(entity =>
        {
            entity.Property(x => x.Caption).HasMaxLength(PortfolioImageProcessor.MaxCaptionLength);
            entity.Property(x => x.ContentType).HasMaxLength(40);
            entity.Property(x => x.SourceName).HasMaxLength(180);
            entity.Property(x => x.Image).IsRequired();
            entity.HasIndex(x => x.SortOrder);
            entity.HasIndex(x => x.SourceName).IsUnique();
        });

        builder.Entity<Consultation>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120);
            entity.Property(x => x.PhoneNumber).HasMaxLength(40);
            entity.Property(x => x.Timeline).HasMaxLength(80);
            entity.Property(x => x.Status)
                .HasConversion(new EnumToStringConverter<ConsultationStatus>())
                .HasMaxLength(40);
        });

        builder.Entity<BookingDeposit>(entity =>
        {
            entity.Property(x => x.SquareBookingId).HasMaxLength(120);
            entity.Property(x => x.SquareCustomerId).HasMaxLength(120);
            entity.Property(x => x.SquareLocationId).HasMaxLength(120);
            entity.Property(x => x.SquareOrderId).HasMaxLength(120);
            entity.Property(x => x.SquareInvoiceId).HasMaxLength(120);
            entity.Property(x => x.Status)
                .HasConversion(new EnumToStringConverter<BookingDepositStatus>())
                .HasMaxLength(40);
            entity.HasIndex(x => x.SquareBookingId).IsUnique();
            entity.HasIndex(x => x.SquareInvoiceId).IsUnique().HasFilter("\"SquareInvoiceId\" IS NOT NULL");
        });

        builder.Entity<SquareWebhookEvent>(entity =>
        {
            entity.Property(x => x.SquareEventId).HasMaxLength(120);
            entity.Property(x => x.EventType).HasMaxLength(80);
            entity.HasIndex(x => x.SquareEventId).IsUnique();
        });

    }
}
