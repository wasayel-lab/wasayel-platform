using System.Globalization;
using ACommerce.Platform.I18n;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

/// <summary>نَوعُ الاستِهلاكِ الَّذي تَضبِطُه ميزانِيَّةُ الوَكيل: رَسائِل، أَعمال، تَعديلات.</summary>
public enum AgentBudgetMeter { Messages, Works, Edits }

/// <summary>
/// <para><b>حُدودُ الوَكيلِ لِكُلِّ باقَة — حُدودٌ مُنتَهِيَةٌ لِلحَجمِ وَالعَدَد.</b>
/// حُدودُ الحَجمِ تَمنَع رِسالَةً واحِدَةً أَن تُنفِقَ رَصيدَ الشَهر، وحُدودُ العَدَدِ
/// تَمنَع تَكراراً يَستَنزِفُ ميزانِيَّةَ الخِدمَة.</para>
/// </summary>
public sealed record AgentBudgetLimits(
    string Tier,
    int SystemPromptChars,
    int InputTokens,
    int OutputTokens,
    int UserMessageChars,
    int EditChars,
    int MessagesPerDay, int MessagesPerWeek, int MessagesPerMonth,
    int WorksPerDay, int WorksPerWeek, int WorksPerMonth,
    int EditsPerDay, int EditsPerWeek, int EditsPerMonth,
    int HistoryTurns, int HistoryChars, int ToolChars);

/// <summary>سَبَبُ رَفضِ الإنفاق: أَيُّ عَدّادٍ وأَيُّ نافِذَةٍ وَما استُهلِكَ مِن حَدِّها.</summary>
public sealed record AgentBudgetRefusal(AgentBudgetMeter Meter, string Window, int Used, int Limit);

/// <summary>نَتيجَةُ الحَجزِ الذَرِّيّ — <c>Metered=false</c> حينَ لا وَثيقَةَ لِلمُستَخدِم (فَلا نَكتُبُ حِساباً مُختَرَعاً).</summary>
public sealed record AgentBudgetReservation(
    bool Allowed, bool Metered, AgentBudgetLimits Limits,
    AgentBudgetRefusal? Refusal, int DayUsed, int DayLimit);

public static class AgentBudgetCatalog
{
    // الأَسعاءُ المَدعومَةُ في السوقِ لِلنَماذِجِ الصَغيرَةِ الرَخيصَةِ تَجعَلُ كُلفَةَ
    // رَدٍّ واحِدٍ أَجزاءً مِن السِنت؛ فَالسَقوفُ أَدناه تُبقي الاستِهلاكُ في نِسبَةٍ
    // صَغيرَةٍ مِن سِعرِ كُلِّ باقَةٍ حَتّى لَو استَهلَكَ المُستَخدِمُ كُلَّ حُدودِها.
    public static readonly AgentBudgetLimits Spark = new(
        "spark",
        SystemPromptChars: 8000, InputTokens: 2200, OutputTokens: 1024,
        UserMessageChars: 700, EditChars: 15000,
        MessagesPerDay: 8, MessagesPerWeek: 20, MessagesPerMonth: 35,
        WorksPerDay: 20, WorksPerWeek: 50, WorksPerMonth: 100,
        EditsPerDay: 20, EditsPerWeek: 50, EditsPerMonth: 100,
        HistoryTurns: 4, HistoryChars: 2200, ToolChars: 400);

    /// <summary>سَقفُ فَترَةِ التَجرِبَة المَجّانِيَّة — أَضيقُ ما يَكفي لِبِناءِ مَتجَرٍ
    /// واحِدٍ وَتَجريدِ الوَكيلِ مَرّاتٍ مَعدودَة، فَلا يَستَنزِفُ مُختبِرٌ واحِدٌ
    /// رَصيدَ النَماذِجِ المُشتَرَكَ. حِسابُ مُراجَعَةِ Google (<c>IsReviewAccount</c>)
    /// مُستَثنى مِن <see cref="StudioTrialPolicy.InTrial"/> فَيَأخُذُ باقَتَه كامِلَةً.</summary>
    public static readonly AgentBudgetLimits Trial = new(
        "trial",
        SystemPromptChars: 8000, InputTokens: 2200, OutputTokens: 1024,
        UserMessageChars: 700, EditChars: 15000,
        MessagesPerDay: 8, MessagesPerWeek: 20, MessagesPerMonth: 35,
        WorksPerDay: 20, WorksPerWeek: 50, WorksPerMonth: 100,
        EditsPerDay: 20, EditsPerWeek: 50, EditsPerMonth: 100,
        HistoryTurns: 4, HistoryChars: 2200, ToolChars: 400);

    public static readonly AgentBudgetLimits Lite = new(
        "lite",
        SystemPromptChars: 11000, InputTokens: 4500, OutputTokens: 1536,
        UserMessageChars: 3000, EditChars: 120000,
        MessagesPerDay: 60, MessagesPerWeek: 240, MessagesPerMonth: 800,
        WorksPerDay: 60, WorksPerWeek: 240, WorksPerMonth: 720,
        EditsPerDay: 25, EditsPerWeek: 100, EditsPerMonth: 300,
        HistoryTurns: 12, HistoryChars: 10000, ToolChars: 1000);

    public static readonly AgentBudgetLimits Growth = new(
        "growth",
        SystemPromptChars: 14000, InputTokens: 6500, OutputTokens: 2048,
        UserMessageChars: 5000, EditChars: 220000,
        MessagesPerDay: 120, MessagesPerWeek: 480, MessagesPerMonth: 1600,
        WorksPerDay: 120, WorksPerWeek: 480, WorksPerMonth: 1440,
        EditsPerDay: 50, EditsPerWeek: 200, EditsPerMonth: 600,
        HistoryTurns: 16, HistoryChars: 16000, ToolChars: 1400);

    public static readonly AgentBudgetLimits Scale = new(
        "scale",
        SystemPromptChars: 18000, InputTokens: 9000, OutputTokens: 3072,
        UserMessageChars: 8000, EditChars: 360000,
        MessagesPerDay: 240, MessagesPerWeek: 960, MessagesPerMonth: 3200,
        WorksPerDay: 240, WorksPerWeek: 960, WorksPerMonth: 2880,
        EditsPerDay: 100, EditsPerWeek: 400, EditsPerMonth: 1200,
        HistoryTurns: 24, HistoryChars: 24000, ToolChars: 2000);

    public static readonly IReadOnlyDictionary<string, AgentBudgetLimits> All =
        new Dictionary<string, AgentBudgetLimits>(StringComparer.OrdinalIgnoreCase)
        {
            ["spark"] = Spark,
            ["lite"] = Lite,
            ["growth"] = Growth,
            ["scale"] = Scale,
        };

    public static AgentBudgetLimits For(string? tier)
        => tier is not null && All.TryGetValue(tier, out var found) ? found : Spark;

    /// <summary>حُدودُ المستخدمِ الفِعليَّة: التَجرِبَةُ المَجّانِيَّةُ غَيرُ المَدفوعَةِ
    /// تَأخُذُ <see cref="Trial"/> وَإِن كانَت باقَتُه المُختارَةُ أَعلى؛ والمُشترَكُ
    /// أَو حِسابُ مُراجَعَةِ Google يَأخُذُ باقَتَه الفِعليَّة.</summary>
    public static AgentBudgetLimits ForUser(StudioUser? user, DateTime nowUtc)
    {
        if (user is null) return Spark;
        if (!StudioPlayEntitlement.HasActivePlay(user, nowUtc)
            && StudioTrialPolicy.InTrial(user, nowUtc))
            return Trial;
        return For(StudioPlayEntitlement.EffectiveTier(user, nowUtc));
    }

    public static int LimitFor(AgentBudgetLimits limits, AgentBudgetMeter meter, string window) => (meter, window) switch
    {
        (AgentBudgetMeter.Messages, "day") => limits.MessagesPerDay,
        (AgentBudgetMeter.Messages, "week") => limits.MessagesPerWeek,
        (AgentBudgetMeter.Messages, "month") => limits.MessagesPerMonth,
        (AgentBudgetMeter.Works, "day") => limits.WorksPerDay,
        (AgentBudgetMeter.Works, "week") => limits.WorksPerWeek,
        (AgentBudgetMeter.Works, "month") => limits.WorksPerMonth,
        (AgentBudgetMeter.Edits, "day") => limits.EditsPerDay,
        (AgentBudgetMeter.Edits, "week") => limits.EditsPerWeek,
        (AgentBudgetMeter.Edits, "month") => limits.EditsPerMonth,
        _ => 0
    };
}

public static class AgentBudgetPolicy
{
    public static string DayKey(DateTime utc)
        => AsUtc(utc).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string WeekKey(DateTime utc)
    {
        var day = AsUtc(utc);
        return $"{ISOWeek.GetYear(day)}-W{ISOWeek.GetWeekOfYear(day):00}";
    }

    public static string MonthKey(DateTime utc)
        => AsUtc(utc).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static DateTime AsUtc(DateTime value)
        => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();

    /// <summary>يُصفِّرُ عَدّاداتَ النَوافِذِ الَّتي انقَضَت فَقَط، ويُبقي الباقِيَة.</summary>
    public static bool ApplyWindowRollover(StudioUser user, DateTime utc)
    {
        var now = AsUtc(utc);
        var changed = false;

        var day = DayKey(now);
        if (!string.Equals(user.AgentDayKey, day, StringComparison.Ordinal))
        {
            user.AgentDayKey = day;
            user.AgentMessagesDay = 0;
            user.AgentWorksDay = 0;
            user.AgentEditsDay = 0;
            changed = true;
        }

        var week = WeekKey(now);
        if (!string.Equals(user.AgentWeekKey, week, StringComparison.Ordinal))
        {
            user.AgentWeekKey = week;
            user.AgentMessagesWeek = 0;
            user.AgentWorksWeek = 0;
            user.AgentEditsWeek = 0;
            changed = true;
        }

        var month = MonthKey(now);
        if (!string.Equals(user.AgentMonthKey, month, StringComparison.Ordinal))
        {
            user.AgentMonthKey = month;
            user.AgentMessagesMonth = 0;
            user.AgentWorksMonth = 0;
            user.AgentEditsMonth = 0;
            changed = true;
        }

        return changed;
    }

    public static int Used(StudioUser user, AgentBudgetMeter meter, string window) => (meter, window) switch
    {
        (AgentBudgetMeter.Messages, "day") => user.AgentMessagesDay,
        (AgentBudgetMeter.Messages, "week") => user.AgentMessagesWeek,
        (AgentBudgetMeter.Messages, "month") => user.AgentMessagesMonth,
        (AgentBudgetMeter.Works, "day") => user.AgentWorksDay,
        (AgentBudgetMeter.Works, "week") => user.AgentWorksWeek,
        (AgentBudgetMeter.Works, "month") => user.AgentWorksMonth,
        (AgentBudgetMeter.Edits, "day") => user.AgentEditsDay,
        (AgentBudgetMeter.Edits, "week") => user.AgentEditsWeek,
        (AgentBudgetMeter.Edits, "month") => user.AgentEditsMonth,
        _ => 0
    };

    private static void Increment(StudioUser user, AgentBudgetMeter meter)
    {
        switch (meter)
        {
            case AgentBudgetMeter.Messages:
                user.AgentMessagesDay++; user.AgentMessagesWeek++; user.AgentMessagesMonth++; break;
            case AgentBudgetMeter.Works:
                user.AgentWorksDay++; user.AgentWorksWeek++; user.AgentWorksMonth++; break;
            case AgentBudgetMeter.Edits:
                user.AgentEditsDay++; user.AgentEditsWeek++; user.AgentEditsMonth++; break;
        }
    }

    /// <summary>أَوَّلُ نافِذَةٍ مُستَنزَفَةٍ (يَوم ثُمَّ أُسبوع ثُمَّ شَهر) — أَو <c>null</c>.</summary>
    public static AgentBudgetRefusal? Refusal(StudioUser user, AgentBudgetLimits limits, AgentBudgetMeter meter)
    {
        foreach (var window in new[] { "day", "week", "month" })
        {
            var used = Used(user, meter, window);
            var limit = AgentBudgetCatalog.LimitFor(limits, meter, window);
            if (used >= limit) return new(meter, window, used, limit);
        }
        return null;
    }

    public static AgentBudgetRefusal? FirstRefusal(
        StudioUser user, AgentBudgetLimits limits, IReadOnlyList<AgentBudgetMeter> meters)
    {
        foreach (var meter in meters)
            if (Refusal(user, limits, meter) is { } refused) return refused;
        return null;
    }

    /// <summary>يَحجِزُ كُلَّ العَدّاداتِ المَطلوبَةِ مَعاً: إمّا تُزادُ كُلُّها أَو لا يُزادُ شَيء.</summary>
    public static AgentBudgetRefusal? TrySpend(
        StudioUser user, AgentBudgetLimits limits, IReadOnlyList<AgentBudgetMeter> meters)
    {
        var refused = FirstRefusal(user, limits, meters);
        if (refused is not null) return refused;
        foreach (var meter in meters.Distinct()) Increment(user, meter);
        return null;
    }

    public static string RefusalText(AgentBudgetRefusal refusal)
    {
        var meter = LocaleCatalog.Text(LocaleCatalog.Arabic, refusal.Meter switch
        {
            AgentBudgetMeter.Messages => "studio.agent.messages",
            AgentBudgetMeter.Works => "studio.agent.works",
            _ => "studio.agent.edits"
        });
        var window = LocaleCatalog.Text(LocaleCatalog.Arabic, refusal.Window switch
        {
            "week" => "studio.agent.week",
            "month" => "studio.agent.month",
            _ => "studio.agent.day"
        });
        return string.Format(
            LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.agent.err_budget"),
            meter, window, refusal.Used, refusal.Limit);
    }

    /// <summary>تَقديرٌ مُتَحَفِّظٌ (٣ أَحرُفٍ لِلتَّوكِن) لِضَبطِ حَجمِ المُطالَبَةِ قَبلَ الإرسال.</summary>
    public static int EstimateTokens(string? text)
        => string.IsNullOrEmpty(text) ? 0 : (text.Length + 2) / 3;

    public static int EstimateTokens(AgentMessage message)
        => EstimateTokens(message.Text)
         + EstimateTokens(message.ToolCall?.Name)
         + EstimateTokens(message.ToolCall?.InputJson)
         + EstimateTokens(message.ToolResult?.Content);

    public static string TrimText(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return "";
        if (text.Length <= maxChars) return text;
        const string ellipsis = "…";
        return maxChars <= ellipsis.Length
            ? text[..maxChars]
            : text[..(maxChars - ellipsis.Length)] + ellipsis;
    }

    /// <summary>يُقلِّصُ حُمولَةَ نِداءِ أَداةٍ قَديمَةٍ إِلى JSON مُختَصَرٍ صالِحٍ إِن تَجاوَزَتِ الحَدّ.</summary>
    public static string CompactToolInput(string? json, int maxChars)
    {
        if (string.IsNullOrEmpty(json)) return "{}";
        if (maxChars <= 0 || json.Length <= maxChars) return json;
        return "{\"_compacted\":true}";
    }

    /// <summary>
    /// يُبقي أَحدَثَ مُبادَلاتِ الجَلسَةِ وَلا يَقطَعُ مُبادَلَةً في نِصفِها:
    /// البِدايَةُ دائِماً رِسالَةُ <c>user</c> لَم يَسبِقها نِداءُ أَداة.
    /// </summary>
    public static List<AgentTurn> CompactTurns(
        IReadOnlyList<AgentTurn> turns, int maxTurns, int maxChars)
    {
        if (turns.Count == 0) return [];
        maxTurns = Math.Max(2, maxTurns);
        maxChars = Math.Max(512, maxChars);

        var start = Math.Max(0, turns.Count - maxTurns);
        while (start > 0 && !IsCleanBoundary(turns, start)) start--;
        while (start < turns.Count - 1 && TurnChars(turns, start) > maxChars)
        {
            var next = NextBoundary(turns, start + 1);
            if (next >= turns.Count) break;
            start = next;
        }
        return turns.Skip(start).ToList();
    }

    private static bool IsCleanBoundary(IReadOnlyList<AgentTurn> turns, int index)
    {
        if (turns[index].Role != "user") return false;
        return index == 0 || turns[index - 1].Tool is null;
    }

    private static int NextBoundary(IReadOnlyList<AgentTurn> turns, int from)
    {
        for (var i = from; i < turns.Count; i++)
            if (IsCleanBoundary(turns, i)) return i;
        return turns.Count;
    }

    private static int TurnChars(IReadOnlyList<AgentTurn> turns, int start)
    {
        var total = 0;
        for (var i = start; i < turns.Count; i++)
        {
            var t = turns[i];
            total += t.Text?.Length ?? 0;
            if (t.Tool is { } tool)
                total += tool.Name.Length + tool.InputJson.Length + (tool.Result?.Length ?? 0);
        }
        return total;
    }

    /// <summary>
    /// يُبقي أَحدَثَ الرَسائِلِ ضِمنَ ميزانِيَّةِ التَّوكِنات، وَلا يَبدَأُ بِـ assistant
    /// أَو بِنَتيجَةِ أَداةٍ يَتيمَةٍ عَن نِداءِ الأَداةِ الَّذي سَبَقَها.
    /// </summary>
    public static List<AgentMessage> TrimMessages(IReadOnlyList<AgentMessage> all, int maxTokens)
    {
        if (all.Count == 0) return [];
        if (maxTokens < 128) maxTokens = 128;

        var list = all.ToList();
        var total = list.Sum(EstimateTokens);
        var start = 0;

        while (start < list.Count - 1 && total > maxTokens)
        {
            total -= EstimateTokens(list[start]);
            start++;
        }

        while (start < list.Count - 1 && (list[start].Role != "user" || list[start].ToolResult is not null))
        {
            total -= EstimateTokens(list[start]);
            start++;
        }

        var kept = list.GetRange(start, list.Count - start);
        if (kept.Sum(EstimateTokens) > maxTokens)
        {
            var last = kept[^1];
            var textBudget = Math.Max(240, maxTokens * 3);
            if (!string.IsNullOrEmpty(last.Text) && last.Text.Length > textBudget)
                kept[^1] = last with { Text = TrimText(last.Text, textBudget) };
        }
        return kept;
    }
}
