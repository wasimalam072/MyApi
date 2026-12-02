namespace MyApi.Application.Contracts.Permissions;

public sealed record PermissionDefinitionResponse(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description);
