namespace ResolveDesk.Application.Users;

/// <summary>
/// Admin-only operations on Agent accounts, shared by the API endpoints and the admin page.
/// </summary>
public interface IAgentManagement
{
    Task<IReadOnlyList<AgentSummary>> ListAgentsAsync(CancellationToken cancellationToken);

    Task<AgentResult> CreateAgentAsync(CreateAgentRequest request, CancellationToken cancellationToken);

    Task<AgentResult> UpdateAgentAsync(Guid agentId, Guid actorId, UpdateAgentRequest request, CancellationToken cancellationToken);

    Task<AgentResult> ToggleActiveAsync(Guid agentId, Guid actorId, CancellationToken cancellationToken);

    Task<AgentSummary?> GetAgentAsync(Guid agentId, CancellationToken cancellationToken);
}

public sealed record CreateAgentRequest(string Email, string Password, string DisplayName);

public sealed record UpdateAgentRequest(string DisplayName, bool IsActive);

public sealed record AgentSummary(Guid Id, string Email, string DisplayName, bool IsActive, DateTimeOffset CreatedAt);

public enum AgentResultStatus
{
    Success,
    ValidationFailed,
    NotFound
}

public sealed record AgentResult(AgentResultStatus Status, Guid? UserId, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Status == AgentResultStatus.Success;

    public static AgentResult Success(Guid userId) => new(AgentResultStatus.Success, userId, []);

    public static AgentResult ValidationFailure(IReadOnlyList<string> errors) =>
        new(AgentResultStatus.ValidationFailed, null, errors);

    public static AgentResult NotFound() =>
        new(AgentResultStatus.NotFound, null, ["The user was not found or is not an agent."]);
}
