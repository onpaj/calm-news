using System.Net.Mail;

namespace CalmNews.Api;

public static class EmailAddress
{
    private const int MaxLength = 254;

    /// <summary>A bare address: a display name or anything else around it is refused.</summary>
    public static bool IsValid(string email) =>
        email.Length <= MaxLength && MailAddress.TryCreate(email, out var parsed) && parsed.Address == email;
}
