using System.Data;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

public static class BootstrapOwner
{
    public static async Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var email = Environment.GetEnvironmentVariable("APP_BOOTSTRAP_OWNER_EMAIL");
        var password = Environment.GetEnvironmentVariable("APP_BOOTSTRAP_OWNER_PASSWORD");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) ||
            !new EmailAddressAttribute().IsValid(email.Trim()))
        {
            Console.Error.WriteLine("Owner kurulumu için geçerli e-posta ve parola gerekli.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var result = await CreateAsync(scope.ServiceProvider, email.Trim(), password, null, cancellationToken);
        if (!result) return 1;
        Console.WriteLine("Owner hesabı oluşturuldu.");
        return 0;
    }

    internal static async Task<bool> CreateAsync(IServiceProvider services, string email, string? password, Guid? provisionedId,
        CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        if (await db.Users.AnyAsync(cancellationToken))
        {
            if (provisionedId is { } id)
            {
                var account = await db.Users.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
                return account is { IsActive: true, EmailConfirmed: true } && account.NormalizedEmail == users.NormalizeEmail(email)
                    && (await users.GetRolesAsync(account)).SequenceEqual(["Owner"], StringComparer.Ordinal)
                    && await db.Users.CountAsync(cancellationToken) == 1;
            }
            Console.Error.WriteLine("Hesap zaten var; Owner kurulumu yalnız boş kurulumda çalışır.");
            return false;
        }
        if (string.IsNullOrEmpty(password)) return false;

        var roleResult = await roles.CreateAsync(new IdentityRole<Guid>("Owner"));
        if (!roleResult.Succeeded)
        {
            Console.Error.WriteLine("Owner rolü oluşturulamadı.");
            return false;
        }

        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };
        if (provisionedId is { } userId) user.Id = userId;
        var userResult = await users.CreateAsync(user, password);
        if (!userResult.Succeeded)
        {
            Console.Error.WriteLine("Owner hesabı oluşturulamadı: " +
                string.Join(", ", userResult.Errors.Select(error => error.Code)));
            return false;
        }

        var assignment = await users.AddToRoleAsync(user, "Owner");
        if (!assignment.Succeeded)
        {
            Console.Error.WriteLine("Owner rolü hesaba atanamadı.");
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
