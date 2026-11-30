using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Accounts.Business;

namespace PantryPress.Domain.Modules.Accounts;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public const string EmailIndexName = "EmailIndex";
    public const string DisplayNameConstraintName = "CK_AspNetUsers_DisplayName";

    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        // Identity's EmailIndex is not unique; its unique-email check runs only in UserManager, so two concurrent
        // sign-ups could create duplicate accounts. The database is the last word. Null emails stay allowed.
        builder.HasIndex(u => u.NormalizedEmail)
            .HasDatabaseName(EmailIndexName)
            .IsUnique()
            .HasFilter("[NormalizedEmail] IS NOT NULL");

        // No name, or one that is not blank (PP5.19a); which characters it may hold is the validator's.
        builder.Property(u => u.DisplayName).HasMaxLength(DisplayNameRules.MaxLength);
        builder.ToTable(table => table.HasCheckConstraint(
            DisplayNameConstraintName,
            $"[{nameof(ApplicationUser.DisplayName)}] IS NULL OR LEN([{nameof(ApplicationUser.DisplayName)}]) > 0"));
    }
}
