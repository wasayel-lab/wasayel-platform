using ACommerce.Templates.Customer.Marketplace.Services.Scopes;

namespace ACommerce.Templates.Customer.Marketplace.Services.Agents;

public static class StudioAgentToolCatalog
{
    public static readonly ScopeRequirement StudioCreateRequirement = new(
        ScopeKind.Platform,
        "tenant.manage",
        RequireAuthenticated: true,
        AllowPlatformAdmin: true,
        AllowStoreOwner: true,
        AllowStoreMember: false,
        AllowSeller: false,
        AllowCustomer: false,
        AllowProvider: false,
        AllowSystem: true);

    public static readonly ScopeRequirement StudioStoreRequirement =
        ScopeRequirement.StoreScope("tenant.manage", allowPlatformAdmin: true);

    public static IReadOnlyList<AgentToolDescriptor> Descriptors()
        => AgentService.BuildAbstractTools()
            .Select(tool => new AgentToolDescriptor(
                tool.Name,
                tool.Description,
                tool.InputSchemaJson,
                tool.Name == "create_tenant"
                    ? StudioCreateRequirement
                    : StudioStoreRequirement,
                SemanticsFor(tool.Name)))
            .ToList();

    public static AgentToolRegistry CreateRegistry(
        IScopedAgentToolHandler legacyHandler,
        IEnumerable<AgentToolRegistration>? additional = null)
    {
        ArgumentNullException.ThrowIfNull(legacyHandler);

        var registrations = Descriptors()
            .Select(descriptor => new AgentToolRegistration(descriptor, legacyHandler))
            .ToList();
        if (additional is not null)
            registrations.AddRange(additional);
        return new AgentToolRegistry(registrations);
    }

    private static AgentToolSemantics SemanticsFor(string toolName)
        => toolName switch
        {
            "create_tenant" => new(
                AgentToolPreview.None,
                AgentToolApply.ExplicitApproval,
                AgentToolRollback.Irreversible),
            _ => new(
                AgentToolPreview.None,
                AgentToolApply.ExplicitApproval,
                AgentToolRollback.None)
        };
}

public sealed class RegisteredStudioToolHandler : IScopedAgentToolHandler
{
    private readonly AgentToolExecutor _executor;

    public RegisteredStudioToolHandler(AgentToolExecutor executor)
    {
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    }

    public async Task<AgentToolHandlerResult> ExecuteAsync(
        AgentToolDescriptor descriptor,
        AgentToolStage stage,
        ScopeContext context,
        System.Text.Json.JsonElement input,
        CancellationToken ct)
    {
        var json = input.GetRawText();
        var (ok, message) = context.Principal.Kind == ScopeActorKind.StoreOwner
                            && context.StoreOwnerUserId is Guid owner
            ? await _executor.ExecuteAsync(descriptor.Name, json, owner, ct)
            : await _executor.ExecuteAsPlatformAdminAsync(
                descriptor.Name, json, context.Principal.StudioUserId ?? Guid.Empty, ct);
        return ok
            ? AgentToolHandlerResult.Success(message)
            : AgentToolHandlerResult.Fail(message);
    }
}
