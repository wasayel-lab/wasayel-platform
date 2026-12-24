namespace ACommerce.Platform.Flows;

public static class FlowProcessStatuses
{
    public const string Active = "active";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All =
        new[] { Active, Completed, Cancelled };

    public static bool IsKnown(string? status) =>
        status is not null && All.Contains(status, StringComparer.Ordinal);
}

public static class FlowEngineCodes
{
    public const string DefinitionInvalid = "flow_definition_invalid";
    public const string ProcessIdInvalid = "process_id_invalid";
    public const string ProcessInvalid = "process_invalid";
    public const string FlowMismatch = "process_flow_mismatch";
    public const string ProcessNotActive = "process_not_active";
    public const string StateUnknown = "process_state_unknown";
    public const string TargetUnknown = "target_state_unknown";
    public const string TransitionNotAllowed = "transition_not_allowed";
    public const string ActorNotAllowed = "actor_not_allowed";
    public const string IdempotencyConflict = "idempotency_conflict";
}

public sealed class FlowProcessEvent
{
    public int Sequence { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Actor { get; set; } = "";
    public string ActionAr { get; set; } = "";
    public string? ActionEn { get; set; }
    public List<string> Effects { get; set; } = new();
    public string? Note { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTime At { get; set; }
}

public sealed class FlowProcess
{
    public string Id { get; set; } = "";
    public string Flow { get; set; } = "";
    public string State { get; set; } = "";
    public string Status { get; set; } = FlowProcessStatuses.Active;
    public string? SubjectKey { get; set; }
    public int Version { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<FlowProcessEvent> Events { get; set; } = new();
}

public sealed record FlowStepResult(
    bool Ok,
    string? RefusalCode,
    FlowProcess? Process,
    FlowProcessEvent? Event,
    bool Replayed,
    string? MessageAr)
{
    public static FlowStepResult Fail(string code, string message) =>
        new(false, code, null, null, false, message);

    public static FlowStepResult Success(
        FlowProcess process, FlowProcessEvent stepEvent, bool replayed = false) =>
        new(true, null, process, stepEvent, replayed, null);
}

public static class FlowEngine
{
    public static FlowStepResult Start(
        FlowDefinition definition,
        string processId,
        DateTime at,
        string? subjectKey = null)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (string.IsNullOrWhiteSpace(processId))
            return FlowStepResult.Fail(
                FlowEngineCodes.ProcessIdInvalid,
                "معرّف العملية فارغ.");

        if (FlowDefinitionValidator.ValidateStructure(definition).Count > 0)
            return FlowStepResult.Fail(
                FlowEngineCodes.DefinitionInvalid,
                $"تعريف التدفّق «{definition.Flow}» غير صالح.");

        if (definition.State(definition.Initial) is null)
            return FlowStepResult.Fail(
                FlowEngineCodes.DefinitionInvalid,
                $"الحالة الابتدائية «{definition.Initial}» غير معلنة.");

        var genesis = definition.Transitions.FirstOrDefault(t =>
            string.Equals(t.From, FlowVocabulary.Genesis, StringComparison.Ordinal)
            && string.Equals(t.To, definition.Initial, StringComparison.Ordinal))
            ?? definition.Transitions.FirstOrDefault(t =>
                string.Equals(t.From, FlowVocabulary.Genesis, StringComparison.Ordinal));

        var actor = genesis?.Actor is { } genesisActor && FlowVocabulary.IsActor(genesisActor)
            ? genesisActor
            : "system";
        var label = genesis?.Label ?? new FlowLabel("بَدء");

        var process = new FlowProcess
        {
            Id = processId.Trim(),
            Flow = definition.Flow,
            State = definition.Initial,
            SubjectKey = subjectKey,
            CreatedAt = at,
            UpdatedAt = at,
            Version = 1
        };

        process.Events.Add(new FlowProcessEvent
        {
            Sequence = 1,
            From = FlowVocabulary.Genesis,
            To = definition.Initial,
            Actor = actor,
            ActionAr = label.Ar,
            ActionEn = label.En,
            Effects = genesis?.EffectKeys.ToList() ?? new List<string>(),
            At = at
        });

        if (definition.State(definition.Initial)?.IsTerminal == true)
            process.Status = FlowProcessStatuses.Completed;

        return FlowStepResult.Success(process, process.Events[0]);
    }

    public static FlowStepResult Advance(
        FlowProcess process,
        FlowDefinition definition,
        string targetState,
        string actor,
        DateTime at,
        string? note = null,
        string? idempotencyKey = null)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(definition);

        if (FlowDefinitionValidator.ValidateStructure(definition).Count > 0)
            return FlowStepResult.Fail(
                FlowEngineCodes.DefinitionInvalid,
                $"تعريف التدفّق «{definition.Flow}» غير صالح.");

        if (!string.Equals(process.Flow, definition.Flow, StringComparison.Ordinal))
            return FlowStepResult.Fail(
                FlowEngineCodes.FlowMismatch,
                $"العملية «{process.Id}» تتبع «{process.Flow}» لا «{definition.Flow}».");

        if (!FlowProcessStatuses.IsKnown(process.Status))
            return FlowStepResult.Fail(
                FlowEngineCodes.ProcessInvalid,
                $"حالة العملية «{process.Status}» خارج المعجم المغلق.");

        var key = (idempotencyKey ?? "").Trim();
        if (key.Length > 0)
        {
            var prior = process.Events.FirstOrDefault(e =>
                string.Equals(e.IdempotencyKey, key, StringComparison.Ordinal));
            if (prior is not null)
            {
                if (string.Equals(prior.To, targetState, StringComparison.Ordinal)
                    && string.Equals(prior.Actor, actor, StringComparison.Ordinal))
                    return FlowStepResult.Success(process, prior, replayed: true);

                return FlowStepResult.Fail(
                    FlowEngineCodes.IdempotencyConflict,
                    $"مفتاح التكرار «{key}» سبق أن استُخدم لانتقال مختلف.");
            }
        }

        if (!string.Equals(process.Status, FlowProcessStatuses.Active, StringComparison.Ordinal))
            return FlowStepResult.Fail(
                FlowEngineCodes.ProcessNotActive,
                $"العملية «{process.Id}» في حالة «{process.Status}» ولا تقبل انتقالاً.");

        if (!FlowVocabulary.IsActor(actor))
            return FlowStepResult.Fail(
                FlowEngineCodes.ActorNotAllowed,
                $"الفاعل «{actor}» خارج معجم الفاعلين المغلق.");

        if (!definition.HasState(process.State))
            return FlowStepResult.Fail(
                FlowEngineCodes.StateUnknown,
                $"حالة العملية «{process.State}» غير معلنة في «{definition.Flow}».");

        if (!definition.HasState(targetState))
            return FlowStepResult.Fail(
                FlowEngineCodes.TargetUnknown,
                $"الحالة الهدف «{targetState}» غير معلنة في «{definition.Flow}».");

        if (!definition.Allows(process.State, targetState))
            return FlowStepResult.Fail(
                FlowEngineCodes.TransitionNotAllowed,
                $"لا انتقال من «{process.State}» إلى «{targetState}» في «{definition.Flow}».");

        var transition = definition.Transition(process.State, targetState, actor);
        if (transition is null)
            return FlowStepResult.Fail(
                FlowEngineCodes.ActorNotAllowed,
                $"الفاعل «{actor}» لا يملك الانتقال من «{process.State}» إلى «{targetState}».");

        var sequence = process.Events.Count == 0
            ? 1
            : process.Events.Max(e => e.Sequence) + 1;

        var stepEvent = new FlowProcessEvent
        {
            Sequence = sequence,
            From = process.State,
            To = targetState,
            Actor = actor,
            ActionAr = transition.Label.Ar,
            ActionEn = transition.Label.En,
            Effects = transition.EffectKeys.ToList(),
            Note = note,
            IdempotencyKey = key.Length > 0 ? key : null,
            At = at
        };

        process.State = targetState;
        process.UpdatedAt = at;
        process.Version++;
        process.Status = definition.State(targetState)?.IsTerminal == true
            ? FlowProcessStatuses.Completed
            : FlowProcessStatuses.Active;
        process.Events.Add(stepEvent);

        return FlowStepResult.Success(process, stepEvent);
    }
}
