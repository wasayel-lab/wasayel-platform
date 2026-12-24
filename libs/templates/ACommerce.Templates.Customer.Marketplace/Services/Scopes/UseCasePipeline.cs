namespace ACommerce.Templates.Customer.Marketplace.Services.Scopes;

public enum ScopeMode
{
    Shadow,
    Enforce
}

public enum ScopeShadowVerdict
{
    AgreeAllowed,
    AgreeRefused,
    DecisionMismatch,
    ScopeMismatch
}

public sealed record LegacyScopeDecision(bool Allowed, string? ScopeKey = null, string? Refusal = null)
{
    public static LegacyScopeDecision Allow(string? scopeKey = null)
        => new(true, scopeKey);

    public static LegacyScopeDecision Deny(string? refusal = null, string? scopeKey = null)
        => new(false, scopeKey, refusal);
}

public sealed record ScopeShadowRecord(
    string UseCaseId,
    ScopeMode Mode,
    bool LegacyAllowed,
    bool ScopedAllowed,
    string? LegacyScopeKey,
    string? ScopedScopeKey,
    string? ScopedRefusal,
    ScopeShadowVerdict Verdict)
{
    public bool Agrees => Verdict is ScopeShadowVerdict.AgreeAllowed or ScopeShadowVerdict.AgreeRefused;
}

public interface IScopeShadowSink
{
    void Record(ScopeShadowRecord record);
}

public sealed class NullScopeShadowSink : IScopeShadowSink
{
    public static NullScopeShadowSink Instance { get; } = new();
    public void Record(ScopeShadowRecord record) { }
}

public static class ScopeShadowComparer
{
    public static ScopeShadowRecord Compare(
        string useCaseId,
        ScopeMode mode,
        ScopeResolution resolution,
        ScopeDecision scoped,
        LegacyScopeDecision legacy)
    {
        var scopedKey = resolution.Ok ? resolution.Context?.ScopeKey : null;

        ScopeShadowVerdict verdict;
        if (!string.IsNullOrWhiteSpace(legacy.ScopeKey)
            && !string.IsNullOrWhiteSpace(scopedKey)
            && !string.Equals(legacy.ScopeKey, scopedKey, StringComparison.Ordinal))
            verdict = ScopeShadowVerdict.ScopeMismatch;
        else if (legacy.Allowed == scoped.Allowed)
            verdict = legacy.Allowed ? ScopeShadowVerdict.AgreeAllowed : ScopeShadowVerdict.AgreeRefused;
        else
            verdict = ScopeShadowVerdict.DecisionMismatch;

        return new(useCaseId, mode, legacy.Allowed, scoped.Allowed,
            legacy.ScopeKey, scopedKey, scoped.Refusal, verdict);
    }
}

public sealed record UseCaseDescriptor(
    string Id,
    ScopeRequirement Requirement,
    ScopeMode Mode = ScopeMode.Shadow);

public sealed record ScopeEvaluation(
    ScopeResolution Resolution,
    ScopeDecision Scoped,
    ScopeShadowRecord Shadow)
{
    public ScopeContext? Context => Resolution.Context;
}

public sealed record UseCaseOutcome<T>(
    bool Ok,
    T? Value,
    string? Refusal,
    ScopeContext? Context,
    ScopeDecision Scoped,
    LegacyScopeDecision Legacy,
    ScopeShadowRecord Shadow);

public sealed class UseCasePipeline
{
    private readonly IScopeResolver _resolver;
    private readonly IScopeShadowSink _shadows;

    public UseCasePipeline(IScopeResolver? resolver = null, IScopeShadowSink? shadows = null)
    {
        _resolver = resolver ?? new ScopeResolver();
        _shadows = shadows ?? NullScopeShadowSink.Instance;
    }

    public IScopeResolver Resolver => _resolver;
    public IScopeShadowSink Shadows => _shadows;

    public ScopeEvaluation Evaluate(
        UseCaseDescriptor descriptor,
        ScopeSignals signals,
        LegacyScopeDecision legacy)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(signals);
        ArgumentNullException.ThrowIfNull(legacy);

        var resolution = _resolver.Resolve(signals);
        var scoped = resolution.Ok && resolution.Context is { } context
            ? ScopePolicy.Authorize(context, descriptor.Requirement)
            : ScopeDecision.Deny(resolution.Refusal ?? ScopeRefusalCodes.WrongScope);
        var shadow = ScopeShadowComparer.Compare(descriptor.Id, descriptor.Mode, resolution, scoped, legacy);
        _shadows.Record(shadow);
        return new(resolution, scoped, shadow);
    }

    public async Task<UseCaseOutcome<T>> RunAsync<T>(
        UseCaseDescriptor descriptor,
        ScopeSignals signals,
        LegacyScopeDecision legacy,
        Func<ScopeContext, CancellationToken, Task<T>> execute,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(execute);

        var evaluation = Evaluate(descriptor, signals, legacy);
        var context = evaluation.Context;
        var allow = descriptor.Mode == ScopeMode.Enforce
            ? evaluation.Scoped.Allowed
            : legacy.Allowed;

        if (!allow)
        {
            var refusal = descriptor.Mode == ScopeMode.Enforce
                ? evaluation.Scoped.Refusal ?? ScopeRefusalCodes.Forbidden
                : legacy.Refusal ?? ScopeRefusalCodes.Forbidden;
            return new(false, default, refusal, context, evaluation.Scoped, legacy, evaluation.Shadow);
        }

        if (context is null)
            return new(false, default,
                evaluation.Resolution.Refusal ?? ScopeRefusalCodes.WrongScope,
                null, evaluation.Scoped, legacy, evaluation.Shadow);

        var value = await execute(context, ct);
        return new(true, value, null, context, evaluation.Scoped, legacy, evaluation.Shadow);
    }
}
