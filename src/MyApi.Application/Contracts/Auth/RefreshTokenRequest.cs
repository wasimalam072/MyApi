namespace MyApi.Application.Contracts.Auth;

public sealed class RefreshTokenRequest
{
    [Required]
    [StringLength(256, MinimumLength = 32)]
    public string RefreshToken { get; init; } = string.Empty;
}
