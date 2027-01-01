using System.Security.Cryptography;
using System.Text;

namespace CalmNews.Core;

/// <summary>A reproducible pseudo-random order: unlike string.GetHashCode, the same in every run.</summary>
public static class StableHash
{
    public static string Of(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
