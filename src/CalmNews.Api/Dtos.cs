using CalmNews.Core.Profiles;
using CalmNews.Core.Review;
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

    public static EventSummaryDto From(Cluster c) => Fill(new EventSummaryDto(), c);

    protected static T Fill<T>(T dto, Cluster c) where T : EventSummaryDto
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
        return dto;
    }
}

/// <summary>Apart from the summary, which MCP also returns and where read marks and actions on topics play no part.</summary>
public class ListedEventDto : EventSummaryDto
{
    public bool IsRead { get; set; }

    /// <summary>The keywords that "more" or "less" of this event would move.</summary>
    public List<string> Topics { get; set; } = [];

    public static ListedEventDto From(Cluster c, bool isRead, IEnumerable<EventKeyword> keywords)
    {
        var dto = Fill(new ListedEventDto(), c);
        dto.IsRead = isRead;
        dto.Topics = [.. TopicPreferences.Topics(keywords)];
        return dto;
    }
}

public class EventDetailDto : EventSummaryDto
{
    public ReviewDto? Review { get; set; }
    public List<ArticleDto> Articles { get; set; } = [];

    public static EventDetailDto From(Cluster cluster, IEnumerable<ArticleEntity> articles, ClusterReview? review)
    {
        var dto = Fill(new EventDetailDto(), cluster);
        dto.Review = review is null ? null : ReviewDto.From(review);
        dto.Articles = [.. articles.Select(a => new ArticleDto
        {
            Title = a.Title, Url = a.UrlCanonical, Source = a.Source.Name, PublishedAt = a.PublishedAt,
        })];
        return dto;
    }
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
}

public class PreferenceDto
{
    /// <summary>"more" or "less".</summary>
    public string Direction { get; set; } = "";
}

public class CreateInviteDto
{
    public string Note { get; set; } = "";
}
