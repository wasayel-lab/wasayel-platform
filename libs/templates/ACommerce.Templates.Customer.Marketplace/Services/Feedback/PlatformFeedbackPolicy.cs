using System.Text.RegularExpressions;

namespace ACommerce.Templates.Customer.Marketplace.Services.Feedback;

public static class PlatformFeedbackKinds
{
    public const string Support = "support";
    public const string Complaint = "complaint";
}

public static class PlatformSupportStatuses
{
    public const string Open = "open";
    public const string Answered = "answered";
    public const string Closed = "closed";
}

public static class PlatformFeatureStatuses
{
    public const string New = "new";
    public const string Planned = "planned";
    public const string InProgress = "in_progress";
    public const string Shipped = "shipped";
    public const string Declined = "declined";
}

public readonly record struct PlatformTextCheck(bool Ok, string Value, string? Error);

/// <summary>قَواعِدُ نَصِّيَّةٌ نَقِيَّةٌ لِطَلَباتِ الدَعمِ والشَكاوى ومَيزاتِ العُمَلاء —
/// بِلا قِراءَةٍ ولا كِتابَة، فَتُختبَرُ وَحدَها وَيَستَعمِلُها الطَرَفُ وَالصَفحَةُ.</summary>
public static class PlatformFeedbackPolicy
{
    public const int MaxSubject = 120;
    public const int MaxBody = 4000;
    public const int MaxReply = 4000;
    public const int MaxAdminNote = 1000;
    public const int MinPriority = 0;
    public const int MaxPriority = 3;

    public static bool IsSupportKind(string? kind) =>
        kind is PlatformFeedbackKinds.Support or PlatformFeedbackKinds.Complaint;

    public static bool IsSupportStatus(string? status) =>
        status is PlatformSupportStatuses.Open
            or PlatformSupportStatuses.Answered
            or PlatformSupportStatuses.Closed;

    public static bool IsFeatureStatus(string? status) =>
        status is PlatformFeatureStatuses.New
            or PlatformFeatureStatuses.Planned
            or PlatformFeatureStatuses.InProgress
            or PlatformFeatureStatuses.Shipped
            or PlatformFeatureStatuses.Declined;

    public static bool CanVote(string? status) =>
        status is PlatformFeatureStatuses.New
            or PlatformFeatureStatuses.Planned
            or PlatformFeatureStatuses.InProgress;

    public static string NormalizeToken(string? value) =>
        (value ?? "").Trim().ToLowerInvariant();

    public static PlatformTextCheck Subject(string? raw, int max = MaxSubject)
    {
        var value = Regex.Replace((raw ?? "").Trim(), @"\s+", " ");
        if (value.Length == 0) return new(false, value, "subject_required");
        if (value.Length > max) return new(false, value, "subject_too_long");
        return new(true, value, null);
    }

    public static PlatformTextCheck Body(string? raw, int max = MaxBody)
    {
        var value = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (value.Length == 0) return new(false, value, "body_required");
        if (value.Length > max) return new(false, value, "body_too_long");
        return new(true, value, null);
    }

    public static PlatformTextCheck OptionalNote(string? raw, int max = MaxAdminNote)
    {
        var value = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (value.Length > max) return new(false, value, "note_too_long");
        return new(true, value, null);
    }

    public static int ClampPriority(int value) => Math.Clamp(value, MinPriority, MaxPriority);

    public static bool TryPriority(string? raw, out int priority)
    {
        priority = MinPriority;
        if (!int.TryParse((raw ?? "").Trim(), out var parsed)) return false;
        if (parsed < MinPriority || parsed > MaxPriority) return false;
        priority = parsed;
        return true;
    }

    public static IOrderedEnumerable<PlatformFeatureRequest> OrderFeatures(
        IEnumerable<PlatformFeatureRequest> items) =>
        items.OrderByDescending(f => f.Priority)
             .ThenByDescending(f => f.VoterIds?.Count ?? 0)
             .ThenBy(f => f.CreatedAt)
             .ThenBy(f => f.Id);
}
