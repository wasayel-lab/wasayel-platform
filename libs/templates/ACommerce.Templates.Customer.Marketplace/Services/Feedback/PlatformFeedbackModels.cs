namespace ACommerce.Templates.Customer.Marketplace.Services.Feedback;

public sealed class PlatformSupportRequest
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = PlatformFeedbackKinds.Support;
    public Guid AuthorId { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string Status { get; set; } = PlatformSupportStatuses.Open;
    public List<PlatformSupportReply> Replies { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class PlatformSupportReply
{
    public Guid Id { get; set; }
    public Guid AuthorId { get; set; }
    public bool FromStaff { get; set; }
    public string Body { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public sealed class PlatformFeatureRequest
{
    public Guid Id { get; set; }
    public Guid AuthorId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Status { get; set; } = PlatformFeatureStatuses.New;
    public int Priority { get; set; }
    public List<Guid> VoterIds { get; set; } = [];
    public string? AdminNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed record SupportReplyView(
    Guid Id, Guid AuthorId, bool FromStaff, string Body, DateTime At, string? AuthorLabel);

public sealed record SupportRequestView(
    Guid Id, string Kind, Guid AuthorId, string Subject, string Body, string Status,
    DateTime CreatedAt, DateTime UpdatedAt, IReadOnlyList<SupportReplyView> Replies, string? AuthorLabel);

public sealed record FeatureRequestView(
    Guid Id, Guid AuthorId, string Title, string Body, string Status, int Priority,
    int Votes, bool VotedByMe, string? AdminNote, DateTime CreatedAt, DateTime UpdatedAt, string? AuthorLabel);

public sealed record SupportActionResult(
    bool Ok, string? Error, Guid? Id, string? Kind, string? Status);

public sealed record FeatureActionResult(
    bool Ok, string? Error, Guid? Id, string? Status, int Votes);

public sealed record FeatureUpdateResult(
    bool Ok, string? Error, Guid? Id, string? Status, int Priority);
