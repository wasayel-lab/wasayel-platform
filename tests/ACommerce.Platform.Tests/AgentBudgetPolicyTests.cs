using System.Globalization;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Xunit;

namespace ACommerce.Platform.Tests;

public class AgentBudgetPolicyTests
{
    [Fact]
    public void Every_tier_has_finite_limits_that_grow_with_the_plan()
    {
        var ordered = new[] { AgentBudgetCatalog.Spark, AgentBudgetCatalog.Lite, AgentBudgetCatalog.Growth, AgentBudgetCatalog.Scale };
        foreach (var tier in ordered)
        {
            foreach (var value in new[]
            {
                tier.SystemPromptChars, tier.InputTokens, tier.OutputTokens,
                tier.UserMessageChars, tier.EditChars,
                tier.MessagesPerDay, tier.MessagesPerWeek, tier.MessagesPerMonth,
                tier.WorksPerDay, tier.WorksPerWeek, tier.WorksPerMonth,
                tier.EditsPerDay, tier.EditsPerWeek, tier.EditsPerMonth,
                tier.HistoryTurns, tier.HistoryChars, tier.ToolChars
            })
            {
                Assert.True(value > 0);
                Assert.True(value < int.MaxValue);
            }
            Assert.True(tier.MessagesPerDay <= tier.MessagesPerWeek);
            Assert.True(tier.MessagesPerWeek <= tier.MessagesPerMonth);
            Assert.True(tier.WorksPerDay <= tier.WorksPerWeek);
            Assert.True(tier.WorksPerWeek <= tier.WorksPerMonth);
            Assert.True(tier.EditsPerDay <= tier.EditsPerWeek);
            Assert.True(tier.EditsPerWeek <= tier.EditsPerMonth);
        }

        for (var i = 1; i < ordered.Length; i++)
        {
            var lower = ordered[i - 1];
            var upper = ordered[i];
            Assert.True(lower.SystemPromptChars <= upper.SystemPromptChars);
            Assert.True(lower.InputTokens <= upper.InputTokens);
            Assert.True(lower.OutputTokens <= upper.OutputTokens);
            Assert.True(lower.UserMessageChars <= upper.UserMessageChars);
            Assert.True(lower.EditChars <= upper.EditChars);
            Assert.True(lower.MessagesPerDay <= upper.MessagesPerDay);
            Assert.True(lower.WorksPerDay <= upper.WorksPerDay);
            Assert.True(lower.EditsPerDay <= upper.EditsPerDay);
            Assert.True(lower.HistoryTurns <= upper.HistoryTurns);
            Assert.True(lower.HistoryChars <= upper.HistoryChars);
            Assert.True(lower.ToolChars <= upper.ToolChars);
        }

        Assert.Equal("spark", AgentBudgetCatalog.For("missing").Tier);
        Assert.Equal("growth", AgentBudgetCatalog.For("Growth").Tier);
    }

    [Fact]
    public void Window_keys_use_utc_calendar_and_rollover_resets_only_expired_windows()
    {
        var now = new DateTime(2026, 12, 23, 10, 30, 0, DateTimeKind.Utc);
        Assert.Equal("2026-12-23", AgentBudgetPolicy.DayKey(now));
        Assert.Equal("2026-12", AgentBudgetPolicy.MonthKey(now));
        Assert.Equal(
            $"{ISOWeek.GetYear(now)}-W{ISOWeek.GetWeekOfYear(now):00}",
            AgentBudgetPolicy.WeekKey(now));

        var user = new StudioUser
        {
            AgentDayKey = AgentBudgetPolicy.DayKey(now.AddDays(-1)),
            AgentWeekKey = AgentBudgetPolicy.WeekKey(now),
            AgentMonthKey = AgentBudgetPolicy.MonthKey(now),
            AgentMessagesDay = 4, AgentMessagesWeek = 7, AgentMessagesMonth = 9,
            AgentWorksDay = 1, AgentWorksWeek = 2, AgentWorksMonth = 3,
            AgentEditsDay = 5, AgentEditsWeek = 6, AgentEditsMonth = 8
        };

        Assert.True(AgentBudgetPolicy.ApplyWindowRollover(user, now));
        Assert.Equal(0, user.AgentMessagesDay);
        Assert.Equal(0, user.AgentWorksDay);
        Assert.Equal(0, user.AgentEditsDay);
        Assert.Equal(7, user.AgentMessagesWeek);
        Assert.Equal(6, user.AgentEditsWeek);
        Assert.Equal(9, user.AgentMessagesMonth);

        user.AgentWeekKey = AgentBudgetPolicy.WeekKey(now.AddDays(-7));
        Assert.True(AgentBudgetPolicy.ApplyWindowRollover(user, now));
        Assert.Equal(0, user.AgentMessagesWeek);
        Assert.Equal(0, user.AgentWorksWeek);
        Assert.Equal(0, user.AgentEditsWeek);
        Assert.Equal(9, user.AgentMessagesMonth);
        Assert.Equal(3, user.AgentWorksMonth);

        user.AgentMonthKey = AgentBudgetPolicy.MonthKey(now.AddMonths(-1));
        Assert.True(AgentBudgetPolicy.ApplyWindowRollover(user, now));
        Assert.Equal(0, user.AgentMessagesMonth);
        Assert.Equal(0, user.AgentWorksMonth);
        Assert.Equal(0, user.AgentEditsMonth);

        Assert.False(AgentBudgetPolicy.ApplyWindowRollover(user, now));
    }

    [Fact]
    public void Spending_increments_all_three_windows_and_refuses_at_the_limit()
    {
        var limits = AgentBudgetCatalog.Spark;
        var user = new StudioUser();
        AgentBudgetPolicy.ApplyWindowRollover(user, DateTime.UtcNow);

        Assert.Null(AgentBudgetPolicy.TrySpend(user, limits, [AgentBudgetMeter.Messages]));
        Assert.Equal(1, user.AgentMessagesDay);
        Assert.Equal(1, user.AgentMessagesWeek);
        Assert.Equal(1, user.AgentMessagesMonth);

        user.AgentMessagesDay = limits.MessagesPerDay;
        var refused = AgentBudgetPolicy.TrySpend(user, limits, [AgentBudgetMeter.Messages]);
        Assert.NotNull(refused);
        Assert.Equal(AgentBudgetMeter.Messages, refused!.Meter);
        Assert.Equal("day", refused.Window);
        Assert.Equal(limits.MessagesPerDay, refused.Limit);
        Assert.Equal(limits.MessagesPerDay, user.AgentMessagesDay);
        Assert.Equal(1, user.AgentMessagesWeek);
    }

    [Fact]
    public void Multi_meter_reservation_is_atomic_when_one_meter_is_exhausted()
    {
        var limits = AgentBudgetCatalog.Spark;
        var user = new StudioUser();
        AgentBudgetPolicy.ApplyWindowRollover(user, DateTime.UtcNow);
        user.AgentEditsDay = limits.EditsPerDay;

        var refused = AgentBudgetPolicy.TrySpend(user, limits,
            [AgentBudgetMeter.Works, AgentBudgetMeter.Edits]);

        Assert.NotNull(refused);
        Assert.Equal(AgentBudgetMeter.Edits, refused!.Meter);
        Assert.Equal("day", refused.Window);
        Assert.Equal(0, user.AgentWorksDay);
        Assert.Equal(0, user.AgentWorksWeek);
        Assert.Equal(0, user.AgentWorksMonth);
        Assert.Equal(0, user.AgentEditsWeek);
        Assert.Equal(0, user.AgentEditsMonth);
    }

    [Fact]
    public void Weekly_and_monthly_windows_are_checked_after_the_daily_window()
    {
        var limits = AgentBudgetCatalog.Spark;
        var user = new StudioUser();
        AgentBudgetPolicy.ApplyWindowRollover(user, DateTime.UtcNow);
        user.AgentWorksWeek = limits.WorksPerWeek;

        var weekly = AgentBudgetPolicy.TrySpend(user, limits, [AgentBudgetMeter.Works]);
        Assert.NotNull(weekly);
        Assert.Equal("week", weekly!.Window);

        user.AgentWorksWeek = 0;
        user.AgentWorksMonth = limits.WorksPerMonth;
        var monthly = AgentBudgetPolicy.TrySpend(user, limits, [AgentBudgetMeter.Works]);
        Assert.NotNull(monthly);
        Assert.Equal("month", monthly!.Window);
        Assert.Equal(0, user.AgentWorksDay);
    }

    [Fact]
    public void Refusal_text_names_the_meter_window_and_numbers()
    {
        var text = AgentBudgetPolicy.RefusalText(
            new AgentBudgetRefusal(AgentBudgetMeter.Edits, "week", 48, 48));
        Assert.Contains("التَعديلات", text);
        Assert.Contains("الأُسبوع", text);
        Assert.Contains("48", text);
    }

    [Fact]
    public void Text_trimming_is_bounded_and_marks_cut_text()
    {
        Assert.Equal("", AgentBudgetPolicy.TrimText(null, 10));
        Assert.Equal("abc", AgentBudgetPolicy.TrimText("abc", 10));
        Assert.Equal("ab…", AgentBudgetPolicy.TrimText("abcdef", 3));
        Assert.Equal("a", AgentBudgetPolicy.TrimText("abc", 1));
    }

    [Fact]
    public void History_trimming_keeps_the_newest_messages_and_never_starts_with_an_orphan()
    {
        var messages = new List<AgentMessage>
        {
            new("assistant", new string('a', 300), null, null),
            new("user", "hello", null, null),
            new("assistant", null, new AgentToolCallOut("1", "set_categories", "{}"), null),
            new("user", null, null, new AgentToolResult("1", "set_categories", "ok")),
            new("assistant", "done", null, null),
        };

        var trimmed = AgentBudgetPolicy.TrimMessages(messages, 45);

        Assert.NotEmpty(trimmed);
        Assert.Equal("user", trimmed[0].Role);
        Assert.Null(trimmed[0].ToolResult);
        Assert.Equal("done", trimmed[^1].Text);
        Assert.True(trimmed.Sum(AgentBudgetPolicy.EstimateTokens) <= 45);
    }


    [Fact]
    public void Session_compaction_drops_old_exchanges_and_starts_at_a_user_boundary()
    {
        var turns = new List<AgentTurn>
        {
            new() { Role = "user", Text = "u1" },
            new() { Role = "assistant", Text = "a1" },
            new() { Role = "user", Text = "u2" },
            new() { Role = "assistant", Tool = new AgentToolCall { Id = "1", Name = "set_categories", InputJson = "{}" } },
            new() { Role = "assistant", Text = "done2" },
            new() { Role = "user", Text = "u3" },
            new() { Role = "assistant", Text = "a3" },
        };

        var compact = AgentBudgetPolicy.CompactTurns(turns, maxTurns: 3, maxChars: 10000);

        Assert.Equal("user", compact[0].Role);
        Assert.Equal("u2", compact[0].Text);
        Assert.Equal("a3", compact[^1].Text);
        Assert.DoesNotContain(compact, t => t.Text == "u1");

        var longTurns = new List<AgentTurn>
        {
            new() { Role = "user", Text = "u1" + new string('x', 200) },
            new() { Role = "assistant", Text = "a1" + new string('x', 200) },
            new() { Role = "user", Text = "u2" + new string('x', 200) },
            new() { Role = "assistant", Text = "a2" + new string('x', 200) },
            new() { Role = "user", Text = "u3" + new string('x', 200) },
            new() { Role = "assistant", Text = "a3" + new string('x', 200) },
        };

        var byChars = AgentBudgetPolicy.CompactTurns(longTurns, maxTurns: 100, maxChars: 512);
        Assert.Equal("user", byChars[0].Role);
        Assert.StartsWith("u3", byChars[0].Text);
        Assert.Equal(2, byChars.Count);
    }

    [Fact]
    public void Tool_payloads_are_compacted_without_breaking_json()
    {
        Assert.Equal("{\"slug\":\"x\"}", AgentBudgetPolicy.CompactToolInput("{\"slug\":\"x\"}", 100));
        Assert.Equal("{\"_compacted\":true}", AgentBudgetPolicy.CompactToolInput(new string('x', 100), 10));
        Assert.Equal("{}", AgentBudgetPolicy.CompactToolInput(null, 10));
    }

    [Fact]
    public async Task Missing_studio_account_is_unmetered_and_never_written()
    {
        var world = new DocWorld();
        var tier = new StudioTierService(world.Store);

        var reservation = await tier.ReserveAgentAsync(Guid.NewGuid(), AgentBudgetMeter.Works);

        Assert.True(reservation.Allowed);
        Assert.False(reservation.Metered);
        Assert.Null(reservation.Refusal);
        Assert.Equal(0, world.SaveCalls);
        Assert.Empty(world.Stored);
    }

    [Fact]
    public async Task Edit_tools_reserve_work_and_edits_for_the_account()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser { Id = owner, Tier = "spark" });
        world.Put(new Tenant
        {
            Id = "budget-store",
            OwnerUserId = owner,
            Categories = new() { new Category { Slug = "general", Label = "عام", Kind = "commercial" } },
        });
        var executor = new AgentToolExecutor(world.Store, new TenantRoleService(world.Store));

        var (ok, message) = await executor.ExecuteAsync("set_categories",
            """{"slug":"budget-store","categories":[{"slug":"x","label":"س","kind":"commercial"}]}""", owner);

        Assert.True(ok, message);
        var user = world.Read<StudioUser>(owner.ToString());
        Assert.NotNull(user);
        Assert.Equal(1, user!.AgentWorksDay);
        Assert.Equal(1, user.AgentWorksWeek);
        Assert.Equal(1, user.AgentWorksMonth);
        Assert.Equal(1, user.AgentEditsDay);
        Assert.Equal(1, user.AgentEditsWeek);
        Assert.Equal(1, user.AgentEditsMonth);
    }

    [Fact]
    public async Task Exhausted_edit_budget_refuses_before_writing_the_tenant()
    {
        var owner = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var world = new DocWorld();
        world.Put(new StudioUser
        {
            Id = owner,
            Tier = "spark",
            AgentDayKey = AgentBudgetPolicy.DayKey(now),
            AgentWeekKey = AgentBudgetPolicy.WeekKey(now),
            AgentMonthKey = AgentBudgetPolicy.MonthKey(now),
            AgentEditsDay = AgentBudgetCatalog.Spark.EditsPerDay,
        });
        world.Put(new Tenant
        {
            Id = "budget-store",
            OwnerUserId = owner,
            Categories = new() { new Category { Slug = "general", Label = "عام", Kind = "commercial" } },
        });
        var executor = new AgentToolExecutor(world.Store, new TenantRoleService(world.Store));

        var (ok, message) = await executor.ExecuteAsync("set_categories",
            """{"slug":"budget-store","categories":[{"slug":"x","label":"س","kind":"commercial"}]}""", owner);

        Assert.False(ok);
        Assert.Contains("التَعديلات", message);
        Assert.Equal(0, world.SaveCalls);
        var user = world.Read<StudioUser>(owner.ToString());
        Assert.Equal(0, user!.AgentWorksDay);
        Assert.Equal(AgentBudgetCatalog.Spark.EditsPerDay, user.AgentEditsDay);
    }

    [Fact]
    public async Task Oversized_edit_payload_is_refused_on_the_free_plan()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser { Id = owner, Tier = "spark" });
        world.Put(new Tenant
        {
            Id = "budget-store",
            OwnerUserId = owner,
            Categories = new() { new Category { Slug = "general", Label = "عام", Kind = "commercial" } },
        });
        var executor = new AgentToolExecutor(world.Store, new TenantRoleService(world.Store));
        var payload = "{\"slug\":\"budget-store\",\"categories\":[{\"slug\":\"x\",\"label\":\""
            + new string('س', AgentBudgetCatalog.Spark.EditChars + 100)
            + "\",\"kind\":\"commercial\"}]}";

        var (ok, message) = await executor.ExecuteAsync("set_categories", payload, owner);

        Assert.False(ok);
        Assert.Contains("التَعديلُ", message);
        Assert.Contains(AgentBudgetCatalog.Spark.EditChars.ToString(), message);
        Assert.Equal(0, world.SaveCalls);
        var user = world.Read<StudioUser>(owner.ToString());
        Assert.Equal(0, user!.AgentEditsDay);
    }

    [Fact]
    public async Task Oversized_user_message_is_refused_without_calling_the_model()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser { Id = owner, Tier = "spark" });
        var backend = new ProbeAgentBackends();
        var agent = new AgentService(world.Store, backend, new StudioAgentSwitch(true));

        var session = await agent.AskAsync(
            new string('س', AgentBudgetCatalog.Spark.UserMessageChars + 1),
            "studio-" + owner.ToString("N"));

        Assert.Equal(0, backend.Calls);
        var turn = Assert.Single(session.Turns);
        Assert.Equal("assistant", turn.Role);
        Assert.Contains(AgentBudgetCatalog.Spark.UserMessageChars.ToString(), turn.Text);
        Assert.Equal(0, world.Read<StudioUser>(owner.ToString())!.AgentMessagesDay);
    }

    [Fact]
    public async Task Exhausted_message_budget_is_refused_before_the_model_call()
    {
        var owner = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var world = new DocWorld();
        world.Put(new StudioUser
        {
            Id = owner,
            Tier = "spark",
            AgentDayKey = AgentBudgetPolicy.DayKey(now),
            AgentWeekKey = AgentBudgetPolicy.WeekKey(now),
            AgentMonthKey = AgentBudgetPolicy.MonthKey(now),
            AgentMessagesDay = AgentBudgetCatalog.Spark.MessagesPerDay,
        });
        var backend = new ProbeAgentBackends();
        var agent = new AgentService(world.Store, backend, new StudioAgentSwitch(true));

        var session = await agent.AskAsync("مرحباً", "studio-" + owner.ToString("N"));

        Assert.Equal(0, backend.Calls);
        Assert.Equal(2, session.Turns.Count);
        Assert.Equal("assistant", session.Turns[^1].Role);
        Assert.Contains("الرَسائِل", session.Turns[^1].Text);
        var user = world.Read<StudioUser>(owner.ToString());
        Assert.Equal(AgentBudgetCatalog.Spark.MessagesPerDay, user!.AgentMessagesDay);
    }
}
