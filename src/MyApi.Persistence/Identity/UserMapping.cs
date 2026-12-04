namespace MyApi.Persistence.Identity;

internal static class UserMapping
{
    public static User ToDomain(this ApplicationUser account) => new()
    {
        Id = account.Id,
        FullName = account.FullName,
        UserName = account.UserName,
        Email = account.Email,
        PhoneNumber = account.PhoneNumber,
        EmailConfirmed = account.EmailConfirmed,
        PhoneNumberConfirmed = account.PhoneNumberConfirmed,
        ConcurrencyStamp = account.ConcurrencyStamp,
        SecurityStamp = account.SecurityStamp
    };
}
