using System.Collections.Concurrent;
using System.Text.Json;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;
using Json.Schema;

namespace ACommerce.Templates.Customer.Marketplace.Services.Agents;

public enum AgentToolStage
{
    Preview,
    Apply,
    Rollback
}

public enum AgentToolPreview
{
    None,
    ReadOnly,
    DryRun
}

public enum AgentToolApply
{
    None,
    Immediate,
    ExplicitApproval
}

public enum AgentToolRollback
{
    None,
    CompensatingUseCase,
    Irreversible
}

public sealed record AgentToolSemantics(
    AgentToolPreview Preview,
    AgentToolApply Apply,
    AgentToolRollback Rollback,
    string? RollbackTool = null);

public sealed record AgentToolDescriptor(
    string Name,
    string Description,
    string InputSchemaJson,
    ScopeRequirement Requirement,
    AgentToolSemantics Semantics);

public sealed record AgentToolHandlerResult(
    bool Ok,
    string Message,
    string? OutputJson = null,
    string? Refusal = null)
{
    public static AgentToolHandlerResult Success(string message, string? outputJson = null)
        => new(true, message, outputJson);

    public static AgentToolHandlerResult Fail(string message, string? refusal = null)
        => new(false, message, null, refusal);
}

public interface IScopedAgentToolHandler
{
    Task<AgentToolHandlerResult> ExecuteAsync(
        AgentToolDescriptor descriptor,
        AgentToolStage stage,
        ScopeContext context,
        JsonElement input,
        CancellationToken ct);
}

public sealed record AgentToolRegistration(
    AgentToolDescriptor Descriptor,
    IScopedAgentToolHandler Handler);

public sealed class AgentToolRegistry
{
    private static readonly ConcurrentDictionary<string, JsonSchema> SchemaCache =
        new(StringComparer.Ordinal);

    private readonly Dictionary<string, AgentToolRegistration> _byName;

    public AgentToolRegistry(IEnumerable<AgentToolRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);

        var all = new List<AgentToolRegistration>();
        var map = new Dictionary<string, AgentToolRegistration>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            ArgumentNullException.ThrowIfNull(registration);
            var descriptor = registration.Descriptor
                ?? throw new ArgumentException("tool descriptor is required");
            if (string.IsNullOrWhiteSpace(descriptor.Name))
                throw new ArgumentException("tool name is required");
            if (string.IsNullOrWhiteSpace(descriptor.InputSchemaJson))
                throw new ArgumentException($"tool '{descriptor.Name}' requires a JSON schema");
            if (!map.TryAdd(descriptor.Name, registration))
                throw new ArgumentException($"duplicate agent tool '{descriptor.Name}'");

            _ = SchemaFor(descriptor);
            all.Add(registration);
        }

        All = all;
        _byName = map;
    }

    public IReadOnlyList<AgentToolRegistration> All { get; }

    public int Count => All.Count;

    public IReadOnlyList<AgentToolDescriptor> AllDescriptors =>
        All.Select(r => r.Descriptor).ToList();

    public bool TryGet(string? name, out AgentToolRegistration registration)
    {
        if (!string.IsNullOrEmpty(name) && _byName.TryGetValue(name, out var found))
        {
            registration = found;
            return true;
        }

        registration = null!;
        return false;
    }

    public AgentToolDescriptor? Descriptor(string? name)
        => TryGet(name, out var registration) ? registration.Descriptor : null;

    public IReadOnlyList<AgentToolDescriptor> ForScope(ScopeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return All
            .Where(r => r.Descriptor.Requirement.Kind == context.Scope.Kind
                        && ScopePolicy.Authorize(context, r.Descriptor.Requirement).Allowed)
            .Select(r => r.Descriptor)
            .ToList();
    }

    public string? ValidateSchema(string toolName, string inputJson)
    {
        if (!TryGet(toolName, out var registration))
            return $"أَداة غَير مَعروفَة: {toolName}";

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(inputJson);
        }
        catch (JsonException ex)
        {
            return "JSON تالِف: " + ex.Message;
        }

        using (document)
        {
            var schema = SchemaFor(registration.Descriptor);
            var results = schema.Evaluate(document.RootElement, new EvaluationOptions
            {
                OutputFormat = OutputFormat.List
            });
            if (results.IsValid) return null;

            var errors = new List<string>();
            foreach (var detail in results.Details)
            {
                if (detail.Errors is not { Count: > 0 } detailErrors) continue;
                var location = detail.InstanceLocation.ToString();
                var prefix = string.IsNullOrEmpty(location) ? "" : location + ": ";
                foreach (var error in detailErrors)
                    errors.Add(prefix + error.Value);
            }

            return errors.Count == 0
                ? "الحُمولَة لا تُطابِق مُخَطَّط الأَداة."
                : string.Join(" | ", errors);
        }
    }

    private static JsonSchema SchemaFor(AgentToolDescriptor descriptor)
        => SchemaCache.GetOrAdd(
            descriptor.InputSchemaJson,
            static json => JsonSchema.FromText(json));
}
