# Fáze 0: měření

`CalmNews.Eval` projde jeden den zpráv a změří triáž, deduplikaci a revizi proti ručně označené zlaté sadě. Spouští se z kořene repozitáře. Každý krok jde pustit znovu a naváže tam, kde skončil. Neúspěšné položky zkusí znovu.

Klíče se čtou z proměnných prostředí `ANTHROPIC_API_KEY` a `OPENAI_API_KEY`. Ulož je do souboru `.env` v kořeni (je v `.gitignore`) a načti před spuštěním:

```sh
set -a; source .env; set +a
```

```sh
alias calm='dotnet run --project src/CalmNews.Eval --'

calm fetch --for-hours 24     # sbírá po 15 minutách; feedy drží jen posledních pár hodin
calm embed                    # placené, pod 0,01 USD
calm triage --limit 20        # zkouška na pár článcích
calm triage                   # placené

calm sample-articles          # 200 článků k označení
calm sample-pairs             # 60 párů k označení
calm report                   # shoda triáže, T_high a T_low

calm sample-events --threshold 0.82   # dosaď naměřený T_high
calm review                           # Opus 5.6, placené
calm review --model claude-sonnet-5-6
calm report
```

Výsledky jsou v `data/day` (jiná složka přes `--dir`), souhrn v `data/day/report.md`. Složka `data/` není v gitu: obsahuje texty vydavatelů a repozitář je veřejný. Označené tabulky si proto zálohuj jinam.

## Jak označovat

Tabulky jsou CSV pro Excel. Neoznačené řádky se přeskočí, překlep ohlásí `report` i s číslem řádku.

**`golden-articles.csv`**

- `Significance`: `low`, `medium`, `high`. Jak moc událost ovlivní společnost, ne jak je zajímavá. `high` znamená „tohle má projít revizí" (skóre od 6,5), `low` je pod 3,5.
- `Category`: jedna hlavní kategorie: `domestic_politics`, `world_politics`, `war_security`, `economy`, `business`, `crime_accidents`, `justice`, `health`, `science`, `tech`, `society`, `culture`, `sport`, `celebrity_lifestyle`, `weather_disasters`, `local`.
- `Sensational`: `yes`, když titulek slibuje víc, než perex dodá, jinak `no`.

**`golden-pairs.csv`**

- `SameEvent`: `yes`, když oba články popisují stejnou událost, `no`, když jen stejné téma.

Páry jsou vybrané rovnoměrně podle podobnosti, aby bylo vidět, kde leží práh. Přesnost a úplnost v reportu proto platí pro tyto páry, ne pro běžný provoz.

**`golden-events.csv`**

- `ExpectedVerdict`: `confirmed`, `single_source`, `developing`, `disputed`, `misleading`, `likely_false`. Vyplň ho dřív, než uvidíš výsledek revize.

## Zdroje

`sources.json` obsahuje zdroje z kapitoly 12 plánu. Všechny mají `weight` 1.0, protože váhy důvěryhodnosti jsou redakční rozhodnutí.

## Změna promptu

Při každé změně promptu nebo schématu zvyš `Version` v `TriagePrompt` nebo `ReviewPrompt`. Výsledky se ukládají zvlášť pro každý model, effort a verzi a `report` je ukáže vedle sebe.
