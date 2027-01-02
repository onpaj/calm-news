using CalmNews.Core.Profiles;
using CalmNews.Core.Review;
using CalmNews.Core.Triage;
using Pgvector;

namespace CalmNews.Infrastructure.Data;

public enum ArticleStatus { New, Embedded, Clustered, Triaged, Failed }

public class Source
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string FeedUrl { get; set; }
    public required string Language { get; set; }
    public bool Enabled { get; set; } = true;
    public double Weight { get; set; } = 1;
    public string? Etag { get; set; }
    public string? LastModified { get; set; }
    public DateTimeOffset? LastFetchedAt { get; set; }
    public string? LastError { get; set; }
    public int ErrorsInRow { get; set; }
    public DateTimeOffset? SkipUntil { get; set; }

    /// <summary>The feed only has thumbnails, too small to show beside an event.</summary>
    public bool HasTinyImages { get; set; }
}

public class ArticleEntity
{
    public long Id { get; set; }
    public int SourceId { get; set; }
    public Source Source { get; set; } = null!;
    public required string UrlCanonical { get; set; }
    public required string Title { get; set; }
    public required string Perex { get; set; }
    public string[] RssCategories { get; set; } = [];
    public string? ImageUrl { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>Hash of the normalised title and perex; equal hashes in different sources mean a reprint.</summary>
    public required string ContentHash { get; set; }
    public Vector? Embedding { get; set; }
    public long? ClusterId { get; set; }
    public Cluster? Cluster { get; set; }

    /// <summary>Events that were too close to call; triage picks one of them or none.</summary>
    public long[] CandidateClusterIds { get; set; } = [];
    public ArticleStatus Status { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public ArticleScore? Score { get; set; }
}

public class ArticleScore
{
    public long ArticleId { get; set; }
    public required TriageScore Value { get; set; }
    public required string Model { get; set; }
    public required string PromptVersion { get; set; }
    public DateTimeOffset ScoredAt { get; set; }
}

public class ArticleKeyword
{
    public long ArticleId { get; set; }
    public required string Keyword { get; set; }
    public KeywordKind Kind { get; set; }
}

public class Cluster
{
    public long Id { get; set; }
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastArticleAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int ArticleCount { get; set; }
    public int SourceCount { get; set; }

    /// <summary>Null until some article of the event has a score; such an event is not shown.</summary>
    public double? Significance { get; set; }
    public double Sensationalism { get; set; }
    public double Negativity { get; set; }
    public Dictionary<string, double> Categories { get; set; } = [];
    public string NeutralTitle { get; set; } = "";
    public string Summary { get; set; } = "";
    public Vector? Centroid { get; set; }
    public int ReviewCount { get; set; }
    public int ReviewFailures { get; set; }
    public int SourceCountAtReview { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Verdict? Verdict { get; set; }
    public List<ArticleEntity> Articles { get; set; } = [];
    public List<ClusterReview> Reviews { get; set; } = [];
}

public class ClusterReview
{
    public long Id { get; set; }
    public long ClusterId { get; set; }
    public required EventReview Value { get; set; }
    public required string Model { get; set; }
    public required string PromptVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long SearchCount { get; set; }
}

/// <summary>A reader without an account. The random id is the secret that gives access.</summary>
public class Profile
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public Thresholds Thresholds { get; set; } = new();
    public string? DigestEmail { get; set; }
    public int DigestHour { get; set; } = 7;
    public DateTimeOffset CreatedAt { get; set; }
    public bool IsAdmin { get; set; }

    /// <summary>Names the reader to the admin. Unlike <see cref="Id"/>, it gives no access to the profile.</summary>
    public Guid AdminId { get; set; }

    /// <summary>The invitation the profile was created from; null when unknown.</summary>
    public string? InviteToken { get; set; }
}

public class Invite
{
    // Enough for one person and a few devices, not for a link that got out.
    public const int MaxUses = 5;

    public required string Token { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public int Uses { get; set; }

    /// <summary>The address the invitation was made for; null when the link is handed over by other means.</summary>
    public string? Email { get; set; }

    /// <summary>When the invitation e-mail was last sent; null when it never was.</summary>
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>
/// The verdict is the label the reader saw, and the event counts as read only while it still has that label.
/// </summary>
public class EventRead
{
    public Guid ProfileId { get; set; }
    public long ClusterId { get; set; }
    public Verdict? Verdict { get; set; }
    public DateTimeOffset ReadAt { get; set; }
}

/// <summary>What a reader has taught about one topic; a row at level 0 is removed. Not linked to events, which retention deletes.</summary>
public class TopicPreference
{
    public Guid ProfileId { get; set; }
    public required string Keyword { get; set; }
    public int Level { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class Digest
{
    public long Id { get; set; }
    public Guid ProfileId { get; set; }
    public Profile Profile { get; set; } = null!;
    public DateOnly Date { get; set; }
    public long[] ClusterIds { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null when not sent: the profile has no e-mail, or sending failed and will be tried again.</summary>
    public DateTimeOffset? SentAt { get; set; }
}

public class LlmUsageEntity
{
    public DateOnly Day { get; set; }
    public required string Stage { get; set; }
    public required string Model { get; set; }
    public int Calls { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long Searches { get; set; }
}
