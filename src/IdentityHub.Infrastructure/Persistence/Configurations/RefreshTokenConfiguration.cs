using IdentityHub.Domain.Entities;
using IdentityHub.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IdentityHub.Infrastructure.Persistence.Configurations;

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.HasKey(b => b.Id);
        builder.Property(b => b.TokenHash)
            .IsRequired()
            .HasMaxLength(128);
        builder.HasIndex(b => b.TokenHash).IsUnique();
        builder.Property(b => b.ReplacedByTokenHash)
            .HasMaxLength(128);
        // Version is a concurrency token so two rotations of the same token can't both commit
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(rt => rt.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}