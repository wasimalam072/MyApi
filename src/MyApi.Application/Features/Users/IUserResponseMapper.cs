namespace MyApi.Application.Features.Users;

public interface IUserResponseMapper
{
    Task<RegisteredUserResponse> MapAsync(
        User user,
        CancellationToken cancellationToken = default);
}
