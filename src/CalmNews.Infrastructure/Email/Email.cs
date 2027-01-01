using System.Globalization;
using System.Net;
using System.Text;
using Azure;
using Azure.Communication.Email;
using CalmNews.Core.Profiles;
using CalmNews.Core.Review;
using CalmNews.Core.Triage;
using CalmNews.Infrastructure.Data;
using Microsoft.Extensions.Logging;

namespace CalmNews.Infrastructure.Email;

public record EmailContentParts(string Subject, string Html, string Text);

public interface IEmailSender
{
    Task SendAsync(string to, EmailContentParts content, CancellationToken ct);
}

public class AzureEmailSender(EmailClient client, string from) : IEmailSender
{
    public Task SendAsync(string to, EmailContentParts content, CancellationToken ct) => client.SendAsync(
        WaitUntil.Started, from, to, content.Subject, content.Html, content.Text, ct);
}

/// <summary>Used when no e-mail service is configured. Failing keeps the digest unsent instead of pretending.</summary>
public class MissingEmailSender : IEmailSender
{
    public Task SendAsync(string to, EmailContentParts content, CancellationToken ct) =>
        throw new InvalidOperationException("E-mail service is not configured.");
}

/// <param name="baseUrl">Public address of the web, without a trailing slash.</param>
public class DigestEmail(string baseUrl)
{
    private static readonly string[] Months =
        ["ledna", "února", "března", "dubna", "května", "června", "července", "srpna", "září", "října", "listopadu", "prosince"];

    public EmailContentParts Render(DateOnly date, IReadOnlyList<CategorySection<Cluster>> sections)
    {
        var day = $"{date.Day}. {Months[date.Month - 1]}";
        var html = new StringBuilder($"""
            <div style="font-family:Georgia,serif;max-width:600px;margin:0 auto;color:#26302c;line-height:1.5">
            <h1 style="font-size:22px;font-weight:normal">Přehled {day}</h1>
            """);
        var text = new StringBuilder($"Přehled {day}\n");
        foreach (var section in sections)
        {
            var heading = TriageCategories.Label(section.Category);
            html.Append($"""
                <h2 style="margin:32px 0 0;font-size:13px;font-weight:normal;letter-spacing:.08em;text-transform:uppercase;color:#5d6b65">{Encode(heading)}</h2>
                """);
            text.Append($"\n{heading.ToUpperInvariant()}\n");
            foreach (var item in section.Events) Append(html, text, item);
        }

        html.Append($"""<p style="margin-top:32px;font-size:13px"><a href="{baseUrl}/nastaveni" style="color:#5d6b65">Nastavení přehledu</a></p></div>""");
        text.Append($"\nNastavení: {baseUrl}/nastaveni\n");
        return new EmailContentParts($"Přehled {day}", html.ToString(), text.ToString());
    }

    private void Append(StringBuilder html, StringBuilder text, Cluster item)
    {
        var link = $"{baseUrl}/udalost/{item.Id.ToString(CultureInfo.InvariantCulture)}";
        var label = Label(item);
        html.Append($"""
            <p style="margin:24px 0 4px;font-size:18px"><a href="{link}" style="color:#1f4d3f">{Encode(item.NeutralTitle)}</a></p>
            <p style="margin:0 0 4px">{Encode(item.Summary)}</p>
            <p style="margin:0;font-size:13px;color:#5d6b65">{Encode(label)}</p>
            """);
        text.Append($"\n{item.NeutralTitle}\n{item.Summary}\n{label}\n{link}\n");
    }

    public static string Label(Cluster item) => $"{VerdictLabel(item.Verdict)} · {Sources(item.SourceCount)}";

    private static string Sources(int count) => count switch { 1 => "1 zdroj", < 5 => $"{count} zdroje", _ => $"{count} zdrojů" };

    private static string VerdictLabel(Verdict? verdict) => verdict switch
    {
        Verdict.Confirmed => "Potvrzeno",
        Verdict.SingleSource => "Jediný zdroj",
        Verdict.Developing => "Vyvíjí se",
        Verdict.Disputed => "Sporné",
        Verdict.Misleading => "Zavádějící podání",
        Verdict.LikelyFalse => "Pravděpodobně nepravda",
        _ => "Neověřeno",
    };

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
