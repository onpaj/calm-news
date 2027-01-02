using System.Text.Json.Serialization;
using CalmNews.Core.Articles;
using CalmNews.Core.Profiles;
using CalmNews.Core.Review;
using CalmNews.Core.Triage;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Pipeline;

namespace CalmNews.Api;

public class EventSummaryDto
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Category { get; set; } = "";
    public double Significance { get; set; }
    public double Sensationalism { get; set; }
    public double Negativity { get; set; }
    public int SourceCount { get; set; }
    public int ArticleCount { get; set; }
    public Verdict? Verdict { get; set; }
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastArticleAt { get; set; }
    public ImageDto? Image { get; set; }

    public static EventSummaryDto From(Cluster c, ArticlePhoto? photo) => Fill(new EventSummaryDto(), c, photo);

    protected static T Fill<T>(T dto, Cluster c, ArticlePhoto? photo) where T : EventSummaryDto
    {
        dto.Id = c.Id;
        dto.Title = c.NeutralTitle;
        dto.Summary = c.Summary;
        dto.Category = EventQuery.MainCategory(c);
        dto.Significance = Math.Round(c.Significance ?? 0, 1);
        dto.Sensationalism = c.Sensationalism;
        dto.Negativity = c.Negativity;
        dto.SourceCount = c.SourceCount;
        dto.ArticleCount = c.ArticleCount;
        dto.Verdict = c.Verdict;
        dto.FirstSeenAt = c.FirstSeenAt;
        dto.LastArticleAt = c.LastArticleAt;
        dto.Image = photo is null ? null : ImageDto.From(photo);
        return dto;
    }
}

/// <summary>Apart from the summary, which MCP also returns and where read marks and actions on topics play no part.</summary>
public class ListedEventDto : EventSummaryDto
{
    public bool IsRead { get; set; }

    /// <summary>The keywords that "more" or "less" of this event would move.</summary>
    public List<string> Topics { get; set; } = [];

    public static ListedEventDto From(Cluster c, bool isRead, ArticlePhoto? photo, IEnumerable<EventKeyword> keywords)
    {
        var dto = Fill(new ListedEventDto(), c, photo);
        dto.IsRead = isRead;
        dto.Topics = [.. TopicPreferences.Topics(keywords)];
        return dto;
    }
}

public class EventDetailDto : EventSummaryDto
{
    /// <summary>Only for a reader in the web app; left out of MCP, where read marks play no part.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsRead { get; set; }
    public ReviewDto? Review { get; set; }
    public List<ArticleDto> Articles { get; set; } = [];

    /// <summary>The most shared first.</summary>
    public List<KeywordDto> Keywords { get; set; } = [];

    /// <param name="articles">With their scores, the earliest first.</param>
    public static EventDetailDto From(Cluster cluster, IReadOnlyList<ArticleEntity> articles, ClusterReview? review, ArticlePhoto? photo)
    {
        var dto = Fill(new EventDetailDto(), cluster, photo);
        dto.Review = review is null ? null : ReviewDto.From(review);
        dto.Articles = [.. articles.Select(a => new ArticleDto
        {
            Title = a.Title, Url = a.UrlCanonical, Source = a.Source.Name, PublishedAt = a.PublishedAt,
        })];
        dto.Keywords = [.. KeywordMerge.Merge(articles.Select(a => a.Score).OfType<ArticleScore>().Select(s => s.Value.Keywords))
            .Select(k => new KeywordDto { Text = k.Text, Kind = k.Kind })];
        return dto;
    }
}

/// <summary>A photo on the publisher's own address, with its credit and the article it comes from.</summary>
public class ImageDto
{
    public string Url { get; set; } = "";
    public string Source { get; set; } = "";
    public string ArticleUrl { get; set; } = "";

    public static ImageDto From(ArticlePhoto photo) => new() { Url = photo.Url, Source = photo.Source, ArticleUrl = photo.ArticleUrl };
}

public class ReviewDto
{
    public List<ClaimDto> Claims { get; set; } = [];
    public string Context { get; set; } = "";
    public string Unknowns { get; set; } = "";
    public string? PrimarySourceUrl { get; set; }
    public double HypeScore { get; set; }
    public Confidence Confidence { get; set; }
    public List<string> Sources { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }

    public static ReviewDto From(ClusterReview review) => new()
    {
        Claims = [.. review.Value.Claims.Select(c => new ClaimDto { Text = c.Text, Status = c.Status, Sources = [.. c.Sources] })],
        Context = review.Value.Context,
        Unknowns = review.Value.Unknowns,
        PrimarySourceUrl = review.Value.PrimarySourceUrl,
        HypeScore = review.Value.HypeScore,
        Confidence = review.Value.Confidence,
        Sources = [.. review.Value.Sources],
        CreatedAt = review.CreatedAt,
    };
}

public class ClaimDto
{
    public string Text { get; set; } = "";
    public ClaimStatus Status { get; set; }
    public List<string> Sources { get; set; } = [];
}

public class ArticleDto
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
}

public class KeywordDto
{
    public string Text { get; set; } = "";
    public KeywordKind Kind { get; set; }
}

public class ReadMarkDto
{
    /// <summary>The label on the card when the reader marked it; null when it had none.</summary>
    public Verdict? Verdict { get; set; }
}

public class ProfileDto
{
    public string Name { get; set; } = "";
    public Thresholds Thresholds { get; set; } = new();
    public string? DigestEmail { get; set; }
    public int DigestHour { get; set; }

    /// <summary>Opens this profile on another device and in RSS readers; ignored on input.</summary>
    public Guid AccessKey { get; set; }

    /// <summary>Whether this profile may use the admin page; ignored on input.</summary>
    public bool IsAdmin { get; set; }
}

public class SetAdminDto
{
    public Guid AccessKey { get; set; }

    /// <summary>Required, so that a request which leaves it out does not clear the flag.</summary>
    public bool? IsAdmin { get; set; }
}

public class PreferenceDto
{
    /// <summary>"more" or "less".</summary>
    public string Direction { get; set; } = "";
}

public class CreateInviteDto
{
    public string? Note { get; set; }

    /// <summary>Where to send the invitation; when empty, nothing is sent.</summary>
    public string? Email { get; set; }
}

public class InviteDto
{
    public string Token { get; set; } = "";
    public string Url { get; set; } = "";
    public string Note { get; set; } = "";
    public string? Email { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public int Uses { get; set; }
    public int MaxUses { get; set; }

    /// <summary>Whether the e-mail went out just now; left out when sending was not tried.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsSent { get; set; }

    public static InviteDto From(Invite invite, string url, bool? isSent = null) => new()
    {
        Token = invite.Token,
        Url = url,
        Note = invite.Note,
        Email = invite.Email,
        SentAt = invite.SentAt,
        CreatedAt = invite.CreatedAt,
        RevokedAt = invite.RevokedAt,
        Uses = invite.Uses,
        MaxUses = Invite.MaxUses,
        IsSent = isSent,
    };
}

/// <summary>A reader as the admin sees them, without anything that opens the profile.</summary>
public class AdminProfileDto
{
    public Guid AdminId { get; set; }
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public bool IsAdmin { get; set; }

    /// <summary>The invitation the reader came from; null, as is the note, when unknown.</summary>
    public string? InviteToken { get; set; }
    public string? InviteNote { get; set; }
}
