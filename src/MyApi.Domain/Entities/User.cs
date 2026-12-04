namespace MyApi.Domain.Entities;

/// <summary>Account data used by application workflows, independent of Identity storage.</summary>
public sealed class User
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string FullName { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public bool EmailConfirmed { get; set; }
    public bool PhoneNumberConfirmed { get; set; }
    public string? ConcurrencyStamp { get; set; }
    public string? SecurityStamp { get; set; }
}
