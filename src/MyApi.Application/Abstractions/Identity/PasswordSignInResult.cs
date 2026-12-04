namespace MyApi.Application.Abstractions.Identity;

public sealed record PasswordSignInResult(bool Succeeded, bool IsLockedOut)
{
    public static PasswordSignInResult Success { get; } = new(true, false);
    public static PasswordSignInResult Failed { get; } = new(false, false);
    public static PasswordSignInResult LockedOut { get; } = new(false, true);
    public static PasswordSignInResult NotAllowed { get; } = new(false, false);
}
