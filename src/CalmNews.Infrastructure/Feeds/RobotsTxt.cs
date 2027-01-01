using System.Text.RegularExpressions;

namespace CalmNews.Infrastructure.Feeds;

/// <summary>The rules of RFC 9309 that apply to one crawler: its own group, otherwise the one for everybody.</summary>
public class RobotsTxt
{
    public static readonly RobotsTxt DisallowAll = new([(false, "/")]);
    private readonly IReadOnlyList<(bool IsAllowed, string Path)> _rules;

    private RobotsTxt(IReadOnlyList<(bool, string)> rules) => _rules = rules;

    public static RobotsTxt Parse(string text, string agent)
    {
        var groups = new List<(List<string> Agents, List<(bool, string)> Rules)>();
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Split('#')[0].Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length < 2) continue;
            var name = parts[0].ToLowerInvariant();
            if (name == "user-agent")
            {
                // Several user-agent lines in a row share the rules that follow them.
                if (groups.Count == 0 || groups[^1].Rules.Count > 0) groups.Add(([], []));
                groups[^1].Agents.Add(parts[1].ToLowerInvariant());
            }
            else if (name is "allow" or "disallow" && groups.Count > 0)
            {
                groups[^1].Rules.Add((name == "allow", parts[1]));
            }
        }

        var own = groups.Where(g => g.Agents.Contains(agent.ToLowerInvariant())).ToList();
        var applicable = own.Count > 0 ? own : groups.Where(g => g.Agents.Contains("*"));
        return new RobotsTxt([.. applicable.SelectMany(g => g.Rules)]);
    }

    /// <summary>The longest matching rule wins, and allow wins a tie.</summary>
    public bool IsAllowed(string pathAndQuery) => _rules
        .Where(rule => rule.Path.Length > 0 && Matches(rule.Path, pathAndQuery))
        .OrderByDescending(rule => rule.Path.Length)
        .ThenByDescending(rule => rule.IsAllowed)
        .Select(rule => rule.IsAllowed)
        .DefaultIfEmpty(true)
        .First();

    private static bool Matches(string rule, string path)
    {
        var isAnchored = rule.EndsWith('$');
        var pattern = "^" + Regex.Escape(isAnchored ? rule[..^1] : rule).Replace(@"\*", ".*") + (isAnchored ? "$" : "");
        return Regex.IsMatch(path, pattern, RegexOptions.NonBacktracking);
    }
}
