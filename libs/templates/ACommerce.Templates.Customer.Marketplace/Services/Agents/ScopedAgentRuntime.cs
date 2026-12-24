using System.Text.Json;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;

namespace ACommerce.Templates.Customer.Marketplace.Services.Agents;

public sealed record AgentToolExecutionResult(
    bool Ok,
    string AgentKey,
    string AgentName,
    string Tool,
    AgentToolStage Stage,
    string Message,
    string? Refusal,
    string? OutputJson,
    ScopeContext? Context,
    AgentToolDescriptor? Descriptor)
{
    public string? RollbackTool => Descriptor?.Semantics.RollbackTool;
}

public sealed class ScopedAgentRuntime
{
    private readonly UseCasePipeline _pipeline;
    private readonly AgentToolRegistry _registry;

    public ScopedAgentRuntime(UseCasePipeline pipeline, AgentToolRegistry registry)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public UseCasePipeline Pipeline => _pipeline;
    public AgentToolRegistry Registry => _registry;

    public static string AgentKey(ScopeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ScopeKey;
    }

    public static string AgentNameFor(ScopeKind kind) => kind switch
    {
        ScopeKind.Platform => "Studio",
        ScopeKind.Store => "Store",
        ScopeKind.Seller => "Seller",
        ScopeKind.Customer => "Customer",
        _ => "Unknown"
    };

    public static string AgentName(ScopeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AgentNameFor(context.Scope.Kind);
    }

    public ScopeResolution Resolve(ScopeSignals signals)
        => _pipeline.Resolver.Resolve(signals);

    public IReadOnlyList<AgentToolDescriptor> ToolsFor(ScopeSignals signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        var resolution = Resolve(signals);
        return resolution.Ok && resolution.Context is { } context
            ? _registry.ForScope(context)
            : Array.Empty<AgentToolDescriptor>();
    }

    public IReadOnlyList<AgentToolDescriptor> ToolsFor(ScopeContext context)
        => _registry.ForScope(context);

    public async Task<AgentToolExecutionResult> ExecuteAsync(
        string toolName,
        string inputJson,
        ScopeSignals signals,
        AgentToolStage stage = AgentToolStage.Apply,
        bool schemaAlreadyValidated = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signals);

        if (!_registry.TryGet(toolName, out var registration))
            return Failed(
                "", "", toolName, stage,
                $"أَداة غَير مَعروفَة: {toolName}",
                "agent_tool_unknown");

        var descriptor = registration.Descriptor;
        var resolution = Resolve(signals);
        var initialContext = resolution.Ok ? resolution.Context : null;
        var initialKey = initialContext is null ? "" : AgentKey(initialContext);
        var initialName = initialContext is null ? "" : AgentName(initialContext);

        if (!StageAllowed(descriptor.Semantics, stage))
            return Failed(
                initialKey, initialName, toolName, stage,
                $"المَرحَلَة «{stage}» غَير مَدعومَةٍ لِأَداة «{toolName}».",
                "agent_tool_stage_unsupported", descriptor);

        var useCase = new UseCaseDescriptor(
            $"agent.{descriptor.Name}.{StageKey(stage)}",
            descriptor.Requirement,
            ScopeMode.Enforce);

        var outcome = await _pipeline.RunAsync(
            useCase,
            signals,
            LegacyScopeDecision.Allow(),
            async (context, token) =>
            {
                if (!schemaAlreadyValidated)
                {
                    var schemaError = _registry.ValidateSchema(toolName, inputJson);
                    if (schemaError is not null)
                        return AgentToolHandlerResult.Fail(
                            schemaError, "agent_tool_schema_invalid");
                }

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(inputJson);
                }
                catch (JsonException ex)
                {
                    return AgentToolHandlerResult.Fail(
                        "JSON تالِف: " + ex.Message, "agent_tool_json_invalid");
                }

                using (document)
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        return AgentToolHandlerResult.Fail(
                            "حُمولَة الأَداة يَجِبُ أَن تَكونَ كائِنَ JSON.",
                            "agent_tool_schema_invalid");

                    return await registration.Handler.ExecuteAsync(
                        descriptor, stage, context, document.RootElement, token);
                }
            },
            ct);

        var key = outcome.Context is { } resolvedContext
            ? AgentKey(resolvedContext)
            : initialKey;
        var agentName = outcome.Context is { } namedContext
            ? AgentName(namedContext)
            : initialName;

        if (!outcome.Ok)
            return Failed(
                key, agentName, toolName, stage,
                $"غَير مَسموح: {outcome.Refusal}",
                outcome.Refusal ?? ScopeRefusalCodes.Forbidden,
                descriptor, outcome.Context);

        var result = outcome.Value!;
        return new AgentToolExecutionResult(
            result.Ok,
            key,
            agentName,
            toolName,
            stage,
            result.Message,
            result.Refusal,
            result.OutputJson,
            outcome.Context,
            descriptor);
    }

    private static bool StageAllowed(AgentToolSemantics semantics, AgentToolStage stage)
        => stage switch
        {
            AgentToolStage.Preview => semantics.Preview != AgentToolPreview.None,
            AgentToolStage.Apply => semantics.Apply != AgentToolApply.None,
            AgentToolStage.Rollback => semantics.Rollback == AgentToolRollback.CompensatingUseCase,
            _ => false
        };

    private static string StageKey(AgentToolStage stage) => stage switch
    {
        AgentToolStage.Preview => "preview",
        AgentToolStage.Apply => "apply",
        AgentToolStage.Rollback => "rollback",
        _ => "unknown"
    };

    private static AgentToolExecutionResult Failed(
        string agentKey,
        string agentName,
        string toolName,
        AgentToolStage stage,
        string message,
        string? refusal,
        AgentToolDescriptor? descriptor = null,
        ScopeContext? context = null)
        => new(
            false, agentKey, agentName, toolName, stage,
            message, refusal, null, context, descriptor);
}
