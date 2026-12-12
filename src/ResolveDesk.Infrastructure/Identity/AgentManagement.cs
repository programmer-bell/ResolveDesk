using Microsoft.AspNetCore.Identity;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Application.Users;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.Infrastructure.Identity;

public sealed class AgentManagement(
    UserManager<ApplicationUser> userManager,
    TimeProvider timeProvider,
    ITicketService ticketService)
    : IAgentManagement
{
    public async Task<IReadOnlyList<AgentSummary>> ListAgentsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var agents = await userManager.GetUsersInRoleAsync(RoleNames.Agent);

        return agents
            .OrderBy(agent => agent.CreatedAt)
            .Select(agent => new AgentSummary(
                agent.Id, agent.Email ?? string.Empty, agent.DisplayName, agent.IsActive, agent.CreatedAt))
            .ToArray();
    }

    public async Task<AgentResult> CreateAgentAsync(CreateAgentRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Length > 100)
        {
            return AgentResult.ValidationFailure(["The display name must be 1 to 100 characters long."]);
        }

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = request.Email,
            Email = request.Email,
            DisplayName = request.DisplayName,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = timeProvider.GetUtcNow()
        };

        var createResult = await userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            return AgentResult.ValidationFailure(createResult.Errors.Select(error => error.Description).ToArray());
        }

        var roleResult = await userManager.AddToRoleAsync(user, RoleNames.Agent);
        if (!roleResult.Succeeded)
        {
            await userManager.DeleteAsync(user);
            return AgentResult.ValidationFailure(roleResult.Errors.Select(error => error.Description).ToArray());
        }

        return AgentResult.Success(user.Id);
    }

    public async Task<AgentResult> UpdateAgentAsync(
        Guid agentId, Guid actorId, UpdateAgentRequest request, CancellationToken cancellationToken)
    {
        var agent = await FindAgentAsync(agentId, cancellationToken);
        if (agent is null)
        {
            return AgentResult.NotFound();
        }

        return await UpdateAsync(agent, actorId, request.DisplayName, request.IsActive, cancellationToken);
    }

    public async Task<AgentResult> ToggleActiveAsync(Guid agentId, Guid actorId, CancellationToken cancellationToken)
    {
        var agent = await FindAgentAsync(agentId, cancellationToken);
        if (agent is null)
        {
            return AgentResult.NotFound();
        }

        return await UpdateAsync(agent, actorId, agent.DisplayName, !agent.IsActive, cancellationToken);
    }

    public async Task<AgentSummary?> GetAgentAsync(Guid agentId, CancellationToken cancellationToken)
    {
        var agent = await FindAgentAsync(agentId, cancellationToken);
        return agent is null
            ? null
            : new AgentSummary(agent.Id, agent.Email ?? string.Empty, agent.DisplayName, agent.IsActive, agent.CreatedAt);
    }

    private async Task<AgentResult> UpdateAsync(
        ApplicationUser agent, Guid actorId, string displayName, bool isActive, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 100)
        {
            return AgentResult.ValidationFailure(["The display name must be 1 to 100 characters long."]);
        }

        var wasActive = agent.IsActive;
        agent.DisplayName = displayName;
        agent.IsActive = isActive;
        if (!isActive)
        {
            // Makes existing login cookies invalid at their next security-stamp check.
            agent.SecurityStamp = Guid.NewGuid().ToString();
        }

        var updateResult = await userManager.UpdateAsync(agent);
        if (!updateResult.Succeeded)
        {
            return AgentResult.ValidationFailure(updateResult.Errors.Select(error => error.Description).ToArray());
        }

        if (wasActive && !isActive)
        {
            // Deactivating an agent returns unfinished work to the shared queue.
            await ticketService.ReleaseAssigneeAsync(agent.Id, actorId, cancellationToken);
        }

        return AgentResult.Success(agent.Id);
    }

    private async Task<ApplicationUser?> FindAgentAsync(Guid agentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await userManager.FindByIdAsync(agentId.ToString());
        if (user is null || !await userManager.IsInRoleAsync(user, RoleNames.Agent))
        {
            return null;
        }

        return user;
    }
}
