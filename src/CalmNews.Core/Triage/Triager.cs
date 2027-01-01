using CalmNews.Core.Articles;
using CalmNews.Core.Llm;

namespace CalmNews.Core.Triage;

public class Triager(ILlmClient llm, ModelSettings settings)
{
    private const int MaxAttempts = 3;

    // Thinking counts towards the limit, so this leaves room well above the ~500 tokens of the answer itself.
    private const int MaxTokens = 8_000;

    public Task<LlmOutcome<TriageScore>> TriageAsync(
        Article article, IReadOnlyList<ClusterCandidate> candidates, CancellationToken ct)
    {
        var request = new LlmRequest(
            settings.Model, settings.Effort, MaxTokens, TriagePrompt.System, TriagePrompt.User(article, candidates), TriagePrompt.Schema());
        return StructuredCall.RunAsync(llm, request, Parse, MaxAttempts, ct);

        TriageScore Parse(LlmResponse response)
        {
            var score = TriageScore.Parse(response.Text);
            return candidates.Any(c => c.Id == score.ClusterChoice) ? score : score with { ClusterChoice = null };
        }
    }
}
