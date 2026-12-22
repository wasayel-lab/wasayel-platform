using ACommerce.Templates.Customer.Marketplace.Services.Audit;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Feedback;

public sealed class PlatformFeedbackService
{
    private readonly IDocumentStore _store;
    private readonly StudioQueries _names;

    public PlatformFeedbackService(IDocumentStore store, StudioQueries names)
    {
        _store = store;
        _names = names;
    }

    public async Task<IReadOnlyList<SupportRequestView>> ListMySupportAsync(
        Guid authorId, string kind, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession(AuditWriter.PlatformScope);
        var rows = await s.Query<PlatformSupportRequest>()
            .Where(x => x.AuthorId == authorId && x.Kind == kind)
            .OrderByDescending(x => x.UpdatedAt)
            .ToListAsync(ct);
        return await MapSupportAsync(rows, ct);
    }

    public async Task<IReadOnlyList<SupportRequestView>> ListAllSupportAsync(
        CancellationToken ct = default)
    {
        await using var s = _store.QuerySession(AuditWriter.PlatformScope);
        var rows = await s.Query<PlatformSupportRequest>()
            .OrderByDescending(x => x.UpdatedAt)
            .Take(300)
            .ToListAsync(ct);
        return await MapSupportAsync(rows, ct);
    }

    public async Task<SupportRequestView?> FindOwnSupportAsync(
        Guid id, Guid authorId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession(AuditWriter.PlatformScope);
        var doc = await s.LoadAsync<PlatformSupportRequest>(id, ct);
        if (doc is null || doc.AuthorId != authorId) return null;
        var views = await MapSupportAsync([doc], ct);
        return views.Count == 0 ? null : views[0];
    }

    public async Task<IReadOnlyList<FeatureRequestView>> ListFeaturesAsync(
        Guid? currentUserId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession(AuditWriter.PlatformScope);
        var rows = await s.Query<PlatformFeatureRequest>().ToListAsync(ct);
        return await MapFeaturesAsync(rows, currentUserId, ct);
    }

    public async Task<SupportActionResult> CreateSupportAsync(
        Guid authorId, string? kindRaw, string? subjectRaw, string? bodyRaw,
        CancellationToken ct = default)
    {
        var kind = PlatformFeedbackPolicy.NormalizeToken(kindRaw);
        if (!PlatformFeedbackPolicy.IsSupportKind(kind))
            return new(false, "kind_invalid", null, null, null);
        var subject = PlatformFeedbackPolicy.Subject(subjectRaw);
        if (!subject.Ok) return new(false, subject.Error, null, kind, null);
        var body = PlatformFeedbackPolicy.Body(bodyRaw);
        if (!body.Ok) return new(false, body.Error, null, kind, null);

        var now = DateTime.UtcNow;
        var doc = new PlatformSupportRequest
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            AuthorId = authorId,
            Subject = subject.Value,
            Body = body.Value,
            Status = PlatformSupportStatuses.Open,
            CreatedAt = now,
            UpdatedAt = now
        };
        await using var s = _store.LightweightSession(AuditWriter.PlatformScope);
        s.Store(doc);
        await s.SaveChangesAsync(ct);
        return new(true, null, doc.Id, kind, doc.Status);
    }

    public async Task<SupportActionResult> AddAuthorReplyAsync(
        Guid requestId, Guid authorId, string? bodyRaw, CancellationToken ct = default)
    {
        var body = PlatformFeedbackPolicy.Body(bodyRaw, PlatformFeedbackPolicy.MaxReply);
        if (!body.Ok) return new(false, body.Error, requestId, null, null);

        await using var s = _store.LightweightSession(AuditWriter.PlatformScope);
        var doc = await s.LoadAsync<PlatformSupportRequest>(requestId, ct);
        if (doc is null) return new(false, "not_found", requestId, null, null);
        if (doc.AuthorId != authorId) return new(false, "forbidden", requestId, doc.Kind, doc.Status);
        if (doc.Status == PlatformSupportStatuses.Closed)
            return new(false, "closed", requestId, doc.Kind, doc.Status);

        var now = DateTime.UtcNow;
        doc.Replies.Add(new PlatformSupportReply
        {
            Id = Guid.NewGuid(),
            AuthorId = authorId,
            FromStaff = false,
            Body = body.Value,
            At = now
        });
        doc.Status = PlatformSupportStatuses.Open;
        doc.UpdatedAt = now;
        s.Store(doc);
        await s.SaveChangesAsync(ct);
        return new(true, null, doc.Id, doc.Kind, doc.Status);
    }

    public async Task<SupportActionResult> StaffRespondAsync(
        Guid requestId, Guid staffId, string? bodyRaw, string? statusRaw,
        CancellationToken ct = default)
    {
        var status = string.IsNullOrWhiteSpace(statusRaw)
            ? null : PlatformFeedbackPolicy.NormalizeToken(statusRaw);
        if (status is not null && !PlatformFeedbackPolicy.IsSupportStatus(status))
            return new(false, "status_invalid", requestId, null, null);

        PlatformTextCheck? body = null;
        if (!string.IsNullOrWhiteSpace(bodyRaw))
        {
            var candidate = PlatformFeedbackPolicy.Body(bodyRaw, PlatformFeedbackPolicy.MaxReply);
            if (!candidate.Ok) return new(false, candidate.Error, requestId, null, null);
            body = candidate;
        }
        if (body is null && status is null)
            return new(false, "empty", requestId, null, null);

        await using var s = _store.LightweightSession(AuditWriter.PlatformScope);
        var doc = await s.LoadAsync<PlatformSupportRequest>(requestId, ct);
        if (doc is null) return new(false, "not_found", requestId, null, null);

        var now = DateTime.UtcNow;
        if (body is { Ok: true } checkedBody)
        {
            doc.Replies.Add(new PlatformSupportReply
            {
                Id = Guid.NewGuid(),
                AuthorId = staffId,
                FromStaff = true,
                Body = checkedBody.Value,
                At = now
            });
        }
        doc.Status = status ?? (body is not null ? PlatformSupportStatuses.Answered : doc.Status);
        doc.UpdatedAt = now;
        s.Store(doc);
        await s.SaveChangesAsync(ct);
        return new(true, null, doc.Id, doc.Kind, doc.Status);
    }

    public async Task<SupportActionResult> CloseSupportAsync(
        Guid requestId, Guid staffId, CancellationToken ct = default)
    {
        var result = await StaffRespondAsync(
            requestId, staffId, null, PlatformSupportStatuses.Closed, ct);
        return result;
    }

    public async Task<FeatureActionResult> CreateFeatureAsync(
        Guid authorId, string? titleRaw, string? bodyRaw, CancellationToken ct = default)
    {
        var title = PlatformFeedbackPolicy.Subject(titleRaw);
        if (!title.Ok) return new(false, title.Error, null, null, 0);
        var body = PlatformFeedbackPolicy.Body(bodyRaw);
        if (!body.Ok) return new(false, body.Error, null, null, 0);

        var now = DateTime.UtcNow;
        var doc = new PlatformFeatureRequest
        {
            Id = Guid.NewGuid(),
            AuthorId = authorId,
            Title = title.Value,
            Body = body.Value,
            Status = PlatformFeatureStatuses.New,
            Priority = 0,
            VoterIds = [authorId],
            CreatedAt = now,
            UpdatedAt = now
        };
        await using var s = _store.LightweightSession(AuditWriter.PlatformScope);
        s.Store(doc);
        await s.SaveChangesAsync(ct);
        return new(true, null, doc.Id, doc.Status, doc.VoterIds.Count);
    }

    public async Task<FeatureActionResult> ToggleVoteAsync(
        Guid featureId, Guid userId, CancellationToken ct = default)
    {
        await using var s = _store.LightweightSession(AuditWriter.PlatformScope);
        var doc = await s.LoadAsync<PlatformFeatureRequest>(featureId, ct);
        if (doc is null) return new(false, "not_found", featureId, null, 0);
        if (!PlatformFeedbackPolicy.CanVote(doc.Status))
            return new(false, "vote_closed", featureId, doc.Status, doc.VoterIds.Count);

        doc.VoterIds ??= [];
        if (doc.VoterIds.Contains(userId)) doc.VoterIds.Remove(userId);
        else doc.VoterIds.Add(userId);
        doc.UpdatedAt = DateTime.UtcNow;
        s.Store(doc);
        await s.SaveChangesAsync(ct);
        return new(true, null, doc.Id, doc.Status, doc.VoterIds.Count);
    }

    public async Task<FeatureUpdateResult> UpdateFeatureAsync(
        Guid featureId, string? statusRaw, string? priorityRaw, string? noteRaw,
        CancellationToken ct = default)
    {
        var status = PlatformFeedbackPolicy.NormalizeToken(statusRaw);
        if (!PlatformFeedbackPolicy.IsFeatureStatus(status))
            return new(false, "status_invalid", featureId, null, 0);
        if (!PlatformFeedbackPolicy.TryPriority(priorityRaw, out var priority))
            return new(false, "priority_invalid", featureId, status, 0);
        var note = PlatformFeedbackPolicy.OptionalNote(noteRaw);
        if (!note.Ok) return new(false, note.Error, featureId, status, priority);

        await using var s = _store.LightweightSession(AuditWriter.PlatformScope);
        var doc = await s.LoadAsync<PlatformFeatureRequest>(featureId, ct);
        if (doc is null) return new(false, "not_found", featureId, null, 0);

        doc.Status = status;
        doc.Priority = priority;
        doc.AdminNote = string.IsNullOrEmpty(note.Value) ? null : note.Value;
        doc.UpdatedAt = DateTime.UtcNow;
        s.Store(doc);
        await s.SaveChangesAsync(ct);
        return new(true, null, doc.Id, doc.Status, doc.Priority);
    }

    private async Task<IReadOnlyList<SupportRequestView>> MapSupportAsync(
        IReadOnlyList<PlatformSupportRequest> rows, CancellationToken ct)
    {
        var labels = new Dictionary<Guid, string?>();
        foreach (var id in rows.SelectMany(r => r.Replies.Select(x => x.AuthorId).Append(r.AuthorId)).Distinct())
            labels[id] = await _names.ActorNameAsync(id, ct);

        return rows.Select(r => new SupportRequestView(
            r.Id, r.Kind, r.AuthorId, r.Subject, r.Body, r.Status,
            r.CreatedAt, r.UpdatedAt,
            r.Replies.Select(x => new SupportReplyView(
                x.Id, x.AuthorId, x.FromStaff, x.Body, x.At,
                labels.GetValueOrDefault(x.AuthorId))).ToList(),
            labels.GetValueOrDefault(r.AuthorId))).ToList();
    }

    private async Task<IReadOnlyList<FeatureRequestView>> MapFeaturesAsync(
        IReadOnlyList<PlatformFeatureRequest> rows, Guid? currentUserId, CancellationToken ct)
    {
        var labels = new Dictionary<Guid, string?>();
        foreach (var id in rows.Select(r => r.AuthorId).Distinct())
            labels[id] = await _names.ActorNameAsync(id, ct);

        return PlatformFeedbackPolicy.OrderFeatures(rows)
            .Select(r => new FeatureRequestView(
                r.Id, r.AuthorId, r.Title, r.Body, r.Status, r.Priority,
                r.VoterIds?.Count ?? 0,
                currentUserId is { } uid && (r.VoterIds?.Contains(uid) ?? false),
                r.AdminNote, r.CreatedAt, r.UpdatedAt,
                labels.GetValueOrDefault(r.AuthorId))).ToList();
    }
}
