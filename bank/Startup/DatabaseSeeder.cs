using Bank.Data;
using Microsoft.AspNetCore.Identity;

namespace Bank.Startup;

public static class DatabaseSeeder
{
    // Alice has a fixed id so the platform's demo data can match it later.
    public const string AliceId = "11111111-1111-1111-1111-111111111111";
    private const string AliceEmail = "alice@bank.test";

    /// <summary>Creates the schema if needed and makes sure Alice exists.</summary>
    public static async Task SeedDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();

        // Demo shortcut: create the schema directly instead of using migrations.
        scope.ServiceProvider.GetRequiredService<BankDb>().Database.EnsureCreated();

        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if (await users.FindByIdAsync(AliceId) is not null) return;

        var alice = new IdentityUser { Id = AliceId, UserName = AliceEmail, Email = AliceEmail };
        var password = app.Configuration["Bank:AlicePassword"] ?? "alice-demo-pass1";
        var result = await users.CreateAsync(alice, password);
        if (!result.Succeeded)
            throw new Exception("Seeding Alice failed: " + string.Join("; ", result.Errors.Select(e => e.Code)));
    }
}
