namespace CalmNews.Infrastructure.Email;

/// <param name="baseUrl">Public address of the web, without a trailing slash.</param>
public class InviteEmail(string baseUrl)
{
    private const string Subject = "Pozvánka do calm-news";
    private const string About = "calm-news je denní přehled zpráv bez senzací: nejvýš deset událostí, na kterých záleží.";
    private const string Ignore = "Pokud tuhle pozvánku nečekáš, můžeš zprávu ignorovat.";

    /// <summary>A page with a button, so that a mail scanner which only opens links does not accept the invitation.</summary>
    public string Url(string token) => $"{baseUrl}/pozvanka/{token}";

    public EmailContentParts Render(string token)
    {
        var link = Url(token);
        var html = $"""
            <div style="font-family:Georgia,serif;max-width:600px;margin:0 auto;color:#26302c;line-height:1.5">
            <h1 style="font-size:22px;font-weight:normal">{Subject}</h1>
            <p>{About}</p>
            <p style="font-size:18px"><a href="{link}" style="color:#1f4d3f">Otevřít pozvánku</a></p>
            <p style="margin-top:32px;font-size:13px;color:#5d6b65">{Ignore}</p>
            </div>
            """;
        return new EmailContentParts(Subject, html, $"{About}\n\n{link}\n\n{Ignore}\n");
    }
}
