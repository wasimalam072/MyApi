namespace MyApi.Application.Abstractions.Identity;

public sealed record IdentityOperationError(string Code, string Description);

public sealed record IdentityOperationResult(bool Succeeded, IReadOnlyList<IdentityOperationError> Errors)
{
    public static IdentityOperationResult Success { get; } = new(true, []);
    public static IdentityOperationResult Failed(params IdentityOperationError[] errors) => new(false, errors);
}
