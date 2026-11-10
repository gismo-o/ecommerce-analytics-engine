using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ECommerceAnalytics.Infrastructure.Accounts;

public sealed class StoreUser : IdentityUser;

// Identity owns password hashing, lockout, stamps and its persistence model.
// DbUp still owns schema changes; never call EnsureCreated/Migrate at API startup.
public sealed class AccountDbContext(DbContextOptions<AccountDbContext> options)
    : IdentityDbContext<StoreUser>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema("accounts");
    }
}
