using ACommerce.Platform.Flows;
using Xunit;

namespace ACommerce.Platform.Tests;

public class FlowEngineTests
{
    static FlowDefinition OfferFlow() => new(
        "deal_stage.marketplace",
        new FlowLabel("مراحل الصفقة", "Deal stages"),
        new[]
        {
            new FlowState("Offered", new FlowLabel("عرض", "Offer")),
            new FlowState("Booked", new FlowLabel("حجز", "Booking")),
            new FlowState("Paid", new FlowLabel("دفع", "Payment"), IsTerminal: true)
        },
        new[]
        {
            new FlowTransition(
                FlowVocabulary.Genesis, "Offered", "initiator",
                new FlowLabel("ابدأ عرض", "Start"),
                new[] { "append_timeline" }),
            new FlowTransition(
                "Offered", "Booked", "counterparty",
                new FlowLabel("احجز", "Book"),
                new[] { "append_timeline" }),
            new FlowTransition(
                "Booked", "Paid", "initiator",
                new FlowLabel("ادفع", "Pay"),
                new[] { "append_timeline", "capture_payment" })
        },
        "Offered");

    static readonly DateTime At = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Start_records_genesis_event_in_the_initial_state()
    {
        var result = FlowEngine.Start(OfferFlow(), "deal-1", At, subjectKey: "deal:1");

        Assert.True(result.Ok);
        var process = result.Process!;
        Assert.Equal("deal-1", process.Id);
        Assert.Equal("deal_stage.marketplace", process.Flow);
        Assert.Equal("Offered", process.State);
        Assert.Equal(FlowProcessStatuses.Active, process.Status);
        Assert.Equal("deal:1", process.SubjectKey);
        Assert.Equal(1, process.Version);
        var step = Assert.Single(process.Events);
        Assert.Equal(FlowVocabulary.Genesis, step.From);
        Assert.Equal("Offered", step.To);
        Assert.Equal("initiator", step.Actor);
        Assert.Equal(new[] { "append_timeline" }, step.Effects);
    }

    [Fact]
    public void Start_refuses_empty_process_id_and_invalid_definition()
    {
        var empty = FlowEngine.Start(OfferFlow(), " ", At);
        Assert.False(empty.Ok);
        Assert.Equal(FlowEngineCodes.ProcessIdInvalid, empty.RefusalCode);

        var broken = new FlowDefinition(
            "broken",
            new FlowLabel("مكسور"),
            new[]
            {
                new FlowState("A", new FlowLabel("أ")),
                new FlowState("A", new FlowLabel("أ"))
            },
            Array.Empty<FlowTransition>(),
            "A");
        var invalid = FlowEngine.Start(broken, "p-1", At);
        Assert.False(invalid.Ok);
        Assert.Equal(FlowEngineCodes.DefinitionInvalid, invalid.RefusalCode);
    }

    [Fact]
    public void Single_terminal_initial_state_starts_completed()
    {
        var one = new FlowDefinition(
            "one",
            new FlowLabel("خطوة"),
            new[] { new FlowState("Done", new FlowLabel("تم"), IsTerminal: true) },
            new[]
            {
                new FlowTransition(
                    FlowVocabulary.Genesis, "Done", "system",
                    new FlowLabel("ابدأ"), new[] { "write_audit" })
            },
            "Done");

        var result = FlowEngine.Start(one, "p-1", At);

        Assert.True(result.Ok);
        Assert.Equal(FlowProcessStatuses.Completed, result.Process!.Status);
    }

    [Fact]
    public void Advance_moves_state_appends_event_and_completes_on_terminal()
    {
        var process = FlowEngine.Start(OfferFlow(), "deal-1", At).Process!;

        var first = FlowEngine.Advance(
            process, OfferFlow(), "Booked", "counterparty", At.AddMinutes(1),
            note: "accepted");

        Assert.True(first.Ok);
        Assert.Equal("Booked", process.State);
        Assert.Equal(2, process.Version);
        Assert.Equal(FlowProcessStatuses.Active, process.Status);
        Assert.Equal(2, process.Events.Count);
        Assert.Equal("Offered", first.Event!.From);
        Assert.Equal("Booked", first.Event.To);
        Assert.Equal("counterparty", first.Event.Actor);
        Assert.Equal("احجز", first.Event.ActionAr);

        var second = FlowEngine.Advance(
            process, OfferFlow(), "Paid", "initiator", At.AddMinutes(2));

        Assert.True(second.Ok);
        Assert.Equal("Paid", process.State);
        Assert.Equal(FlowProcessStatuses.Completed, process.Status);
        Assert.Equal(new[] { "append_timeline", "capture_payment" }, second.Event!.Effects);

        var afterTerminal = FlowEngine.Advance(
            process, OfferFlow(), "Offered", "initiator", At.AddMinutes(3));
        Assert.False(afterTerminal.Ok);
        Assert.Equal(FlowEngineCodes.ProcessNotActive, afterTerminal.RefusalCode);
    }

    [Fact]
    public void Advance_refuses_wrong_actor_and_wrong_transition()
    {
        var process = FlowEngine.Start(OfferFlow(), "deal-1", At).Process!;

        var wrongActor = FlowEngine.Advance(
            process, OfferFlow(), "Booked", "initiator", At.AddMinutes(1));
        Assert.False(wrongActor.Ok);
        Assert.Equal(FlowEngineCodes.ActorNotAllowed, wrongActor.RefusalCode);
        Assert.Equal("Offered", process.State);

        var wrongTransition = FlowEngine.Advance(
            process, OfferFlow(), "Paid", "initiator", At.AddMinutes(1));
        Assert.False(wrongTransition.Ok);
        Assert.Equal(FlowEngineCodes.TransitionNotAllowed, wrongTransition.RefusalCode);

        var unknownTarget = FlowEngine.Advance(
            process, OfferFlow(), "Ghost", "initiator", At.AddMinutes(1));
        Assert.False(unknownTarget.Ok);
        Assert.Equal(FlowEngineCodes.TargetUnknown, unknownTarget.RefusalCode);

        var badActor = FlowEngine.Advance(
            process, OfferFlow(), "Booked", "stranger", At.AddMinutes(1));
        Assert.False(badActor.Ok);
        Assert.Equal(FlowEngineCodes.ActorNotAllowed, badActor.RefusalCode);
    }

    [Fact]
    public void Either_actor_accepts_both_parties_and_flow_mismatch_is_refused()
    {
        var definition = new FlowDefinition(
            "either_flow",
            new FlowLabel("أي طرف"),
            new[]
            {
                new FlowState("Open", new FlowLabel("مفتوح")),
                new FlowState("Closed", new FlowLabel("مغلق"), IsTerminal: true)
            },
            new[]
            {
                new FlowTransition(
                    FlowVocabulary.Genesis, "Open", "system",
                    new FlowLabel("ابدأ"), new[] { "append_timeline" }),
                new FlowTransition(
                    "Open", "Closed", "either",
                    new FlowLabel("أغلق"), new[] { "append_timeline" })
            },
            "Open");

        var process = FlowEngine.Start(definition, "p-1", At).Process!;
        var other = new FlowDefinition(
            "other",
            new FlowLabel("آخر"),
            definition.States,
            definition.Transitions,
            "Open");

        var mismatched = FlowEngine.Advance(
            process, other, "Closed", "initiator", At.AddMinutes(1));
        Assert.False(mismatched.Ok);
        Assert.Equal(FlowEngineCodes.FlowMismatch, mismatched.RefusalCode);

        var byInitiator = FlowEngine.Advance(
            process, definition, "Closed", "initiator", At.AddMinutes(1));
        Assert.True(byInitiator.Ok);
        Assert.Equal("Closed", process.State);
    }

    [Fact]
    public void Idempotency_key_replays_same_step_and_conflicts_on_different_step()
    {
        var process = FlowEngine.Start(OfferFlow(), "deal-1", At).Process!;

        var first = FlowEngine.Advance(
            process, OfferFlow(), "Booked", "counterparty", At.AddMinutes(1),
            idempotencyKey: "step-book");
        Assert.True(first.Ok);
        Assert.False(first.Replayed);

        var replay = FlowEngine.Advance(
            process, OfferFlow(), "Booked", "counterparty", At.AddMinutes(2),
            idempotencyKey: "step-book");
        Assert.True(replay.Ok);
        Assert.True(replay.Replayed);
        Assert.Equal(2, process.Version);
        Assert.Equal(2, process.Events.Count);

        var conflict = FlowEngine.Advance(
            process, OfferFlow(), "Paid", "initiator", At.AddMinutes(3),
            idempotencyKey: "step-book");
        Assert.False(conflict.Ok);
        Assert.Equal(FlowEngineCodes.IdempotencyConflict, conflict.RefusalCode);
    }
}
