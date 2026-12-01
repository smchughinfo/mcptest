using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bank.Data;

/// <summary>The bank's database: just the standard Identity tables (users, roles, ...) in SQLite.</summary>
public class BankDb(DbContextOptions<BankDb> options) : IdentityDbContext<IdentityUser>(options);
