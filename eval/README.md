# Phase 0: measurements

`CalmNews.Eval` goes through one day of news and measures triage, deduplication and review against a golden set labelled by hand. Run it from the root of the repository. Every step can be run again and continues where it stopped. It retries failed items.

The keys are read from the environment variables `ANTHROPIC_API_KEY` and `OPENAI_API_KEY`. Put them in a `.env` file in the root (it is in `.gitignore`) and load it first:

```sh
set -a; source .env; set +a
```

```sh
alias calm='dotnet run --project src/CalmNews.Eval --'

calm fetch --for-hours 24     # fetches every 15 minutes; feeds hold only the last few hours
calm embed                    # paid, under 0.01 USD
calm triage --limit 20        # a trial on a few articles
calm triage                   # paid

calm sample-articles          # 200 articles to label
calm sample-pairs             # 60 pairs to label
calm report                   # triage agreement, T_high and T_low

calm sample-events --threshold 0.82   # use the measured T_high
calm review                           # Opus 5.6, paid
calm review --model claude-sonnet-5-6
calm report
```

The results are in `data/day` (change the folder with `--dir`), with a summary in `data/day/report.md`. The `data/` folder is not in git: it contains publishers' texts and the repository is public. So back up your labelled sheets elsewhere.

## How to label

The sheets are CSV files for Excel. Rows without a label are skipped, and `report` points out a typo with its row number.

**`golden-articles.csv`**

- `Significance`: `low`, `medium`, `high`. How much the event affects society, not how interesting it is. `high` means "this should be reviewed" (a score of 6.5 or more), `low` is below 3.5.
- `Category`: one main category: `domestic_politics`, `world_politics`, `war_security`, `economy`, `business`, `crime_accidents`, `justice`, `health`, `science`, `tech`, `society`, `culture`, `sport`, `celebrity_lifestyle`, `weather_disasters`, `local`. `domestic_politics` is Czech politics only; the internal politics of any other country is `world_politics`.
- `Sensational`: `yes` when the headline promises more than the lead delivers, otherwise `no`.

**`golden-pairs.csv`**

- `SameEvent`: `yes` when both articles describe the same event, `no` when they only share a topic.

The pairs are picked evenly by similarity, to show where the threshold lies. Precision and recall in the report therefore hold for these pairs, not for normal operation.

**`golden-events.csv`**

- `ExpectedVerdict`: `confirmed`, `single_source`, `developing`, `disputed`, `misleading`, `likely_false`. Fill it in before you see the result of the review.

## Sources

`sources.json` contains the sources from chapter 12 of the plan. All of them have a `weight` of 1.0, because credibility weights are an editorial decision.

## Changing a prompt

With every change of a prompt or a schema, increase `Version` in `TriagePrompt` or `ReviewPrompt`. Results are stored separately for each model, effort and version, and `report` shows them side by side.
